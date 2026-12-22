using System.Collections.ObjectModel;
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
    private ModuleDescriptor? _selectedSearchResult;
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
        TimeProvider? time = null)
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

        Modules = catalog.Modules;
        NavItems = catalog.Modules.Select(m => new NavItemViewModel(m)).ToList();
        RailItems = ModuleSections.Rail.Select(catalog.Find).OfType<ModuleDescriptor>().Select(m => new NavItemViewModel(m)).ToList();
        SettingsItem = catalog.Find(ModuleIds.Settings) is { } settings ? new NavItemViewModel(settings) : null;
        GoUpCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleSections.SectionOf(_navigation.CurrentModule?.Id ?? ModuleIds.Home) ?? ModuleIds.Home));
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

    /// <summary>Buttons in the floating dock, one per module.</summary>
    public IReadOnlyList<NavItemViewModel> NavItems { get; }

    /// <summary>The places in the side rail.</summary>
    public IReadOnlyList<NavItemViewModel> RailItems { get; }

    public NavItemViewModel? SettingsItem { get; }

    /// <summary>True when the page belongs to a place that can be gone back to.</summary>
    public bool HasParent => IsDetailPage && _navigation.CurrentModule?.Id != ModuleIds.Settings;

    /// <summary>Which place is lit, or -1 on the Settings page.</summary>
    public int RailIndex => _navigation.CurrentModule is { } module && ModuleSections.SectionOf(module.Id) is { } section
        ? RailItems.ToList().FindIndex(i => i.Id == section)
        : -1;

    /// <summary>True on a page inside a place, which shows a way back.</summary>
    public bool IsDetailPage => _navigation.CurrentModule is { } module && !ModuleSections.IsPlace(module.Id);

    public string ParentTitle => _navigation.CurrentModule is { } module && _catalog.Find(ModuleSections.SectionOf(module.Id) ?? ModuleIds.Home) is { } parent ? parent.Title : string.Empty;

    /// <summary>Goes from a detail page to the place it belongs to.</summary>
    public IRelayCommand GoUpCommand { get; }

    public IRelayCommand GoHomeCommand { get; }

    public IRelayCommand OpenSettingsCommand { get; }

    /// <summary>True on the Home page, where avgstef starts.</summary>
    public bool IsHome => string.Equals(_navigation.CurrentModule?.Id, ModuleIds.Home, StringComparison.Ordinal);

    public NotificationCenterViewModel Notifications { get; }

    /// <summary>The in-app confirmation dialog shown over the whole window.</summary>
    public ConfirmationService Confirmation { get; }

    public ObservableCollection<ModuleDescriptor> SearchResults { get; } = new();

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
    public ModuleDescriptor? SelectedSearchResult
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

    public void OpenSearchResult(ModuleDescriptor module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _navigation.NavigateTo(module.Id);
        ClearSearch();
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
        foreach (var module in _catalog.Search(SearchQuery))
        {
            SearchResults.Add(module);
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

        foreach (var item in NavItems)
        {
            item.IsActive = string.Equals(item.Id, module?.Id, StringComparison.Ordinal);
        }

        foreach (var item in RailItems)
        {
            item.IsActive = module is not null && string.Equals(item.Id, ModuleSections.SectionOf(module.Id), StringComparison.Ordinal);
        }

        if (SettingsItem is not null)
        {
            SettingsItem.IsActive = module?.Id == ModuleIds.Settings;
        }

        OnPropertyChanged(nameof(IsHome));
        OnPropertyChanged(nameof(HasParent));
        OnPropertyChanged(nameof(RailIndex));
        OnPropertyChanged(nameof(IsDetailPage));
        OnPropertyChanged(nameof(ParentTitle));
        CurrentPage = _navigation.CurrentPage;
        CurrentTitle = module?.Title ?? string.Empty;
        CurrentSubtitle = module?.Summary ?? string.Empty;
        RebuildHero();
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
