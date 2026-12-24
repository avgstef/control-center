using System.Collections.ObjectModel;
using System.ComponentModel;
using avgstef.App.Services;
using avgstef.Core.Modules;
using avgstef.Core.SystemInfo;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>State of the application shell: sidebar, page host, top bar status, global search and notifications.</summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly IModuleCatalog _catalog;
    private readonly INavigationService _navigation;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IUiDispatcher _dispatcher;

    private ModuleDescriptor? _selectedModule;
    private bool _syncingSelection;
    private object? _currentPage;
    private string _currentTitle = string.Empty;
    private string _currentSubtitle = string.Empty;
    private string _searchQuery = string.Empty;
    private bool _isSearchOpen;
    private FoundItem? _selectedSearchResult;
    private INotifyPropertyChanged? _watchedPage;
    private Area? _area;
    private string? _tab;
    private readonly FindAnything _find;
    private string _windowsLabel = "Detecting Windows…";
    private bool _isElevated;
    private string _cpuStatus = "—";
    private string _memoryStatus = "—";
    private PageHeroViewModel? _hero;
    private readonly AppearanceState _appearance;
    private readonly TimeProvider _time;

    public ShellViewModel(
        IModuleCatalog catalog,
        INavigationService navigation,
        ISystemInfoProvider systemInfo,
        LiveMonitorService monitor,
        NotificationCenterViewModel notifications,
        IUiDispatcher dispatcher,
        ConfirmationService confirmation,
        AppearanceState? appearance = null,
        TimeProvider? time = null,
        FindAnything? find = null)
    {
        _appearance = appearance ?? new AppearanceState();
        _time = time ?? TimeProvider.System;
        Confirmation = confirmation ?? throw new ArgumentNullException(nameof(confirmation));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        ArgumentNullException.ThrowIfNull(monitor);
        Notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        _find = find ?? new FindAnything(catalog, navigation);
        Modules = catalog.Modules;
        RailItems = ModuleSections.Areas.Select(a => (Module: catalog.Find(a.Id), a.Title)).Where(a => a.Module is not null).Select(a => new NavItemViewModel(a.Module!, a.Title)).ToList();
        SettingsItem = catalog.Find(ModuleIds.Settings) is { } settings ? new NavItemViewModel(settings) : null;
        GoHomeCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Home));
        OpenSettingsCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Settings));
        OpenFirstSearchResultCommand = new RelayCommand(OpenFirstSearchResult);
        ClearSearchCommand = new RelayCommand(ClearSearch);
        NavigateCommand = new RelayCommand<string>(id =>
        {
            if (!string.IsNullOrEmpty(id))
            {
                _navigation.NavigateTo(id);
            }
        });

        _navigation.Navigated += (_, _) => SyncFromNavigation();
        _appearance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppearanceState.DisplayName))
            {
                RebuildHero();
            }
        };
        monitor.SampleTaken += (_, sample) => UpdateLiveStatus(sample);
    }

    public IReadOnlyList<ModuleDescriptor> Modules { get; }

    /// <summary>Layout-related personalization (scale, dock position) for the window to bind to.</summary>
    public AppearanceState Appearance => _appearance;

    /// <summary>The hero at the top of the current page; null on the home hub.</summary>
    public PageHeroViewModel? Hero
    {
        get => _hero;
        private set => SetProperty(ref _hero, value);
    }

    /// <summary>The places in the side rail.</summary>
    public IReadOnlyList<NavItemViewModel> RailItems { get; }

    public NavItemViewModel? SettingsItem { get; }

    /// <summary>The pages of the area that is open.</summary>
    public ObservableCollection<AreaTabViewModel> Tabs { get; } = new();

    /// <summary>One page needs no tabs.</summary>
    public bool HasTabs => Tabs.Count > 1;

    /// <summary>Which place is lit, or -1 on the Settings page.</summary>
    public int RailIndex => _area is { } area ? RailItems.ToList().FindIndex(i => i.Id == area.Id) : -1;

    public IRelayCommand GoHomeCommand { get; }

    public IRelayCommand OpenSettingsCommand { get; }

    /// <summary>True on the Home page, where avgstef starts.</summary>
    public bool IsHome => string.Equals(_navigation.CurrentModule?.Id, ModuleIds.Home, StringComparison.Ordinal);

    public NotificationCenterViewModel Notifications { get; }

    /// <summary>The in-app confirmation dialog shown over the whole window.</summary>
    public ConfirmationService Confirmation { get; }

    public ObservableCollection<FoundItem> SearchResults { get; } = new();

    public IRelayCommand OpenFirstSearchResultCommand { get; }

    public IRelayCommand ClearSearchCommand { get; }

    public IRelayCommand<string> NavigateCommand { get; }

    public string ProductName => AppInfo.ProductName;

    public string VersionLabel => "v" + AppInfo.Version;

    public ModuleDescriptor? SelectedModule
    {
        get => _selectedModule;
        set
        {
            if (SetProperty(ref _selectedModule, value) && value is not null && !_syncingSelection)
            {
                _navigation.NavigateTo(value.Id);
            }
        }
    }

    public object? CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
    }

    /// <summary>1 when the opened page lies further right in the tabs than the last one, -1 further left, 0 in another area.</summary>
    public int PageSide { get; private set; }

    /// <summary>1 when the opened area lies further down in the sidebar than the last one, -1 further up, 0 in the same area.</summary>
    public int PageHeightSide { get; private set; } = 1;

    /// <summary>Counts the opened pages, so that a page can move again when it shows another of its own parts.</summary>
    public int PageStamp { get; private set; }

    public string CurrentTitle
    {
        get => _currentTitle;
        private set => SetProperty(ref _currentTitle, value);
    }

    public string CurrentSubtitle
    {
        get => _currentSubtitle;
        private set => SetProperty(ref _currentSubtitle, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value ?? string.Empty))
            {
                UpdateSearchResults();
            }
        }
    }

    public bool IsSearchOpen
    {
        get => _isSearchOpen;
        set => SetProperty(ref _isSearchOpen, value);
    }

    public bool HasNoSearchResults => !string.IsNullOrWhiteSpace(SearchQuery) && SearchResults.Count == 0;

    /// <summary>Selecting a result (mouse or keyboard) opens it.</summary>
    public FoundItem? SelectedSearchResult
    {
        get => _selectedSearchResult;
        set
        {
            if (SetProperty(ref _selectedSearchResult, value) && value is not null)
            {
                // Defer so the result list is not modified while it is still processing the selection.
                _dispatcher.Post(() => OpenSearchResult(value));
            }
        }
    }

    public string WindowsLabel
    {
        get => _windowsLabel;
        private set => SetProperty(ref _windowsLabel, value);
    }

    public bool IsElevated
    {
        get => _isElevated;
        private set
        {
            if (SetProperty(ref _isElevated, value))
            {
                OnPropertyChanged(nameof(PrivilegeLabel));
                OnPropertyChanged(nameof(PrivilegeDescription));
            }
        }
    }

    public string PrivilegeLabel => IsElevated ? "Administrator" : "Standard user";

    public string PrivilegeDescription => IsElevated
        ? "avgstef is running with administrator rights."
        : "avgstef is running without administrator rights. Features that need them will ask first.";

    public string CpuStatus
    {
        get => _cpuStatus;
        private set => SetProperty(ref _cpuStatus, value);
    }

    public string MemoryStatus
    {
        get => _memoryStatus;
        private set => SetProperty(ref _memoryStatus, value);
    }

    /// <summary>Reads static status and opens the home hub. Call once after startup.</summary>
    public void Initialize()
    {
        var os = _systemInfo.GetOperatingSystem();
        WindowsLabel = $"{os.ProductName} · {os.BuildLabel}";
        IsElevated = _systemInfo.IsProcessElevated();
        _navigation.NavigateTo(ModuleIds.Home);
    }

    public void OpenSearchResult(FoundItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ClearSearch();
        item.Open();
    }

    private void OpenFirstSearchResult()
    {
        if (SearchResults.Count > 0)
        {
            OpenSearchResult(SearchResults[0]);
        }
    }

    private void ClearSearch()
    {
        _selectedSearchResult = null;
        OnPropertyChanged(nameof(SelectedSearchResult));
        SearchQuery = string.Empty;
    }

    private void UpdateSearchResults()
    {
        SearchResults.Clear();
        foreach (var item in _find.Search(SearchQuery))
        {
            SearchResults.Add(item);
        }

        IsSearchOpen = !string.IsNullOrWhiteSpace(SearchQuery);
        OnPropertyChanged(nameof(HasNoSearchResults));
    }

    private void SyncFromNavigation()
    {
        var module = _navigation.CurrentModule;
        _syncingSelection = true;
        try
        {
            SelectedModule = module;
        }
        finally
        {
            _syncingSelection = false;
        }

        if (!ReferenceEquals(_watchedPage, _navigation.CurrentPage))
        {
            if (_watchedPage is not null)
            {
                _watchedPage.PropertyChanged -= OnPageChanged;
            }

            _watchedPage = _navigation.CurrentPage is IPageWithSections ? _navigation.CurrentPage as INotifyPropertyChanged : null;
            if (_watchedPage is not null)
            {
                _watchedPage.PropertyChanged += OnPageChanged;
            }
        }

        SyncTabs();

        if (SettingsItem is not null)
        {
            SettingsItem.IsActive = module?.Id == ModuleIds.Settings;
        }

        OnPropertyChanged(nameof(IsHome));
        CurrentPage = _navigation.CurrentPage;
        CurrentTitle = _area?.Title ?? module?.Title ?? string.Empty;
        CurrentSubtitle = module?.Summary ?? string.Empty;
        RebuildHero();
    }

    /// <summary>A page can change its own part, for example when a button on it leads to another one.</summary>
    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "Tab" or "SelectedTab")
        {
            SyncTabs();
        }
    }

    private void SyncTabs()
    {
        var found = _navigation.CurrentModule is { } module ? ModuleSections.Find(module.Id, (_navigation.CurrentPage as IPageWithSections)?.CurrentSection) : null;
        NoteWay(found);
        if (found?.Area.Id != _area?.Id || found is null)
        {
            _area = found?.Area;
            Tabs.Clear();
            foreach (var tab in _area?.Tabs ?? [])
            {
                Tabs.Add(new AreaTabViewModel(tab, () => _navigation.NavigateTo(tab.Target)));
            }

            OnPropertyChanged(nameof(HasTabs));
        }

        foreach (var tab in Tabs)
        {
            tab.IsActive = tab.Target == found?.Tab.Target;
        }

        foreach (var item in RailItems)
        {
            item.IsActive = item.Id == _area?.Id;
        }

        OnPropertyChanged(nameof(RailIndex));
    }

    /// <summary>Remembers from which side the next page comes, so its movement matches the place that was clicked.</summary>
    private void NoteWay((Area Area, AreaTab Tab)? found)
    {
        var target = found?.Tab.Target ?? _navigation.CurrentModule?.Id;
        if (target == _tab)
        {
            return;
        }

        // Settings and everything outside the areas lies below them.
        int Place(Area? area) => area is null ? int.MaxValue : ModuleSections.Areas.ToList().FindIndex(a => a.Id == area.Id);
        if (found is { } next && next.Area.Id == _area?.Id)
        {
            var tabs = next.Area.Tabs.Select(t => t.Target).ToList();
            (PageSide, PageHeightSide) = (tabs.IndexOf(next.Tab.Target) < tabs.IndexOf(_tab!) ? -1 : 1, 0);
        }
        else
        {
            (PageSide, PageHeightSide) = (0, _tab is not null && Place(found?.Area) < Place(_area) ? -1 : 1);
        }

        _tab = target;
        PageStamp++;
        OnPropertyChanged(nameof(PageSide));
        OnPropertyChanged(nameof(PageHeightSide));
        OnPropertyChanged(nameof(PageStamp));
    }

    /// <summary>Name used in greetings: the chosen display name, or the PC name.</summary>
    public string GreetingName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_appearance.DisplayName))
            {
                return _appearance.DisplayName;
            }

            try
            {
                return _systemInfo.MachineName;
            }
            catch (Exception)
            {
                return "there";
            }
        }
    }

    private void RebuildHero()
    {
        var module = _navigation.CurrentModule;
        if (module is null || ModuleSections.IsPlace(module.Id) || module.Id == ModuleIds.Settings)
        {
            Hero = null;
            return;
        }

        var related = ModuleRelations.For(module.Id)
            .Select(id => _catalog.Find(id))
            .OfType<ModuleDescriptor>()
            .Select(m => new RelatedModule(m.Id, m.Title, m.IconKey, m.IsAvailable))
            .ToList();
        var stats = (_navigation.CurrentPage as IHasHeroStats)?.HeroStats ?? [];
        foreach (var stat in stats)
        {
            stat.Hint ??= HeroStatHints.For(stat.Label);
        }

        var greeting = $"{DashboardViewModel.BuildGreeting(_time.GetLocalNow().Hour)}, {GreetingName}";
        Hero = new PageHeroViewModel(module, related, stats, greeting);
    }

    private void UpdateLiveStatus(PerformanceSample sample)
    {
        CpuStatus = sample.CpuUsagePercent is { } cpu ? $"{cpu:0}%" : "…";
        MemoryStatus = sample.Memory is { } memory ? $"{memory.UsagePercent:0}%" : "n/a";
    }
}
