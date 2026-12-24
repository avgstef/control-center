using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using System.IO;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Modules;
using avgstef.Core.Software;
using avgstef.Core.SystemInfo;
using avgstef.Infrastructure.Software;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public enum SoftwareTab
{
    Discover,
    Installed,
    Updates,
    Activity,
}

/// <summary>A package row with selection and one primary action.</summary>
public sealed class PackageItemViewModel : ObservableObject
{
    private bool _isSelected;

    public PackageItemViewModel(WinGetPackage package, string actionText, IAsyncRelayCommand action, bool canSelect)
    {
        Package = package ?? throw new ArgumentNullException(nameof(package));
        ActionText = actionText;
        ActionCommand = action ?? throw new ArgumentNullException(nameof(action));
        CanSelect = canSelect;
    }

    public WinGetPackage Package { get; }

    public string Name => Package.Name;

    public string Id => Package.Id;

    public string SourceText => Package.IsFromRepository ? Package.Source! : "Local";

    public string VersionText => Package.HasUpdate
        ? $"{Package.Version ?? "?"}  →  {Package.AvailableVersion}"
        : Package.Version ?? "Unknown version";

    public string ActionText { get; }

    public IAsyncRelayCommand ActionCommand { get; }

    public bool CanSelect { get; }

    public event EventHandler? SelectionChanged;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}

/// <summary>A tile in the Discover catalog.</summary>
public sealed class CatalogItemViewModel : ObservableObject
{
    private static readonly string[] AvatarColors = ["#FFFF7A1A", "#FF19E3FF", "#FF9B6BFF", "#FF2EE59D", "#FFFFC145", "#FFFF4D8D", "#FF4D8DFF"];

    private bool _isSelected;
    private bool _isInstalled;
    private string? _iconPath;

    public CatalogItemViewModel(CatalogApp app, IRelayCommand install)
    {
        App = app ?? throw new ArgumentNullException(nameof(app));
        InstallCommand = install ?? throw new ArgumentNullException(nameof(install));
    }

    public event EventHandler? SelectionChanged;

    public CatalogApp App { get; }

    public string Name => App.Name;

    public string Id => App.Id;

    public string Description => App.Description;

    public string Initial => App.Name[..1].ToUpperInvariant();

    /// <summary>A stable colour per app for its letter tile (no third-party logos are bundled).</summary>
    public string AvatarColor => AvatarColors[StableHash(App.Id) % AvatarColors.Length];

    public IRelayCommand InstallCommand { get; }

    /// <summary>Cached icon from the publisher's website, or null to show the letter tile.</summary>
    public string? IconPath { get => _iconPath; set => SetProperty(ref _iconPath, value); }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value && !IsInstalled))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool IsInstalled
    {
        get => _isInstalled;
        set
        {
            if (SetProperty(ref _isInstalled, value) && value)
            {
                IsSelected = false;
            }
        }
    }

    internal static int StableHash(string text)
    {
        var hash = 17;
        foreach (var c in text)
        {
            hash = unchecked((hash * 31) + char.ToLowerInvariant(c));
        }

        return Math.Abs(hash % 100_000);
    }
}

public sealed record CategoryOption(AppCategory? Category, string Title);

public sealed class HistoryItemViewModel
{
    public HistoryItemViewModel(SoftwareOperationRecord record)
    {
        Record = record ?? throw new ArgumentNullException(nameof(record));
    }

    public SoftwareOperationRecord Record { get; }

    public string Title => $"{Record.Kind} · {Record.PackageName}";

    public string Detail => Record.Message;

    public string TimeText => Record.Timestamp.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    public string OutcomeText => Record.Outcome == OperationOutcome.Unverified ? "Not verified" : Record.Outcome.ToString();

    public string Severity => Record.Outcome switch
    {
        OperationOutcome.Succeeded => "Success",
        OperationOutcome.Failed => "Error",
        _ => "Warning",
    };
}

/// <summary>
/// Software Manager: discover and install packages with WinGet, review installed software, apply updates,
/// and follow the queue and history. Every change is confirmed first and verified afterwards.
/// </summary>
public sealed class SoftwareManagerViewModel : ObservableObject, IPageLifecycle, IHasHeroStats, IPageWithSections
{
    private HeroStat[]? _heroStats;

    /// <summary>Live figures for the page hero; created on first use and kept up to date from this view model's own changes.</summary>
    public IReadOnlyList<HeroStat> HeroStats
    {
        get
        {
            if (_heroStats is null)
            {
                _heroStats =
                [
                new("WinGet", "—", "Icon.Package"),
                new("Installed", "—", "Icon.Grid"),
                new("Updates", "—", "Icon.Download"),
                new("Catalog", "—", "Icon.Sparkle"),
                ];
                PropertyChanged += (_, _) => RefreshHeroStats();
                Updates.CollectionChanged += OnHeroCollectionChanged;
                if (UpdateCenter is not null)
                {
                    UpdateCenter.AppUpdates.CollectionChanged += OnHeroCollectionChanged;
                }

                CatalogItems.CollectionChanged += OnHeroCollectionChanged;
                Installed.CollectionChanged += OnHeroCollectionChanged;
                RefreshHeroStats();
            }

            return _heroStats;
        }
    }

    private void OnHeroCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshHeroStats();

    private void RefreshHeroStats()
    {
        if (_heroStats is null)
        {
            return;
        }

        _heroStats[0].Value = HeroStat.Show(IsWinGetAvailable switch { true => "Ready", false => "Missing", _ => "Checking" });
        _heroStats[1].Value = HeroStat.Show(_allInstalled.Count == 0 ? "—" : _allInstalled.Count.ToString(CultureInfo.CurrentCulture));
        _heroStats[2].Value = HeroStat.Show((UpdateCenter?.AppUpdates.Count ?? Updates.Count).ToString(CultureInfo.CurrentCulture));
        _heroStats[3].Value = HeroStat.Show(CatalogItems.Count.ToString(CultureInfo.CurrentCulture));
    }

    public const string AppInstallerStoreLink = "ms-windows-store://pdp/?productid=9NBLGGH4NNS1";

    private readonly IWinGetClient _winget;
    private readonly SoftwareQueueService _queue;
    private readonly IOperationHistoryStore _history;
    private readonly IConfirmationService _confirm;
    private readonly IShellLauncher _launcher;
    private readonly IAppIconProvider _icons;
    private readonly ILogger<SoftwareManagerViewModel> _logger;
    private bool _iconsRequested;

    private SoftwareTab _selectedTab = SoftwareTab.Discover;
    private bool? _isWinGetAvailable;
    private string _winGetStatus = "Checking for WinGet…";
    private string _searchQuery = string.Empty;
    private string _installedFilter = string.Empty;
    private bool _isBusy;
    private string? _message;
    private bool _installedLoaded;
    private bool _updatesLoaded;
    private List<PackageItemViewModel> _allInstalled = [];
    private readonly List<CatalogItemViewModel> _catalog;
    private CategoryOption _selectedCategory;
    private bool _hasSearched;
    private HashSet<string> _installedIds = new(StringComparer.OrdinalIgnoreCase);
    private bool _installedIdsLoading;

    public SoftwareManagerViewModel(
        IWinGetClient winget,
        SoftwareQueueService queue,
        IOperationHistoryStore history,
        IConfirmationService confirm,
        IShellLauncher launcher,
        IAppIconProvider icons,
        ILogger<SoftwareManagerViewModel> logger,
        UpdateCenterViewModel? updateCenter = null)
    {
        UpdateCenter = updateCenter;
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _winget = winget ?? throw new ArgumentNullException(nameof(winget));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        SearchCommand = new AsyncRelayCommand(SearchAsync, () => CanUseWinGet && !IsBusy && !string.IsNullOrWhiteSpace(SearchQuery));
        InstallSelectedCommand = new AsyncRelayCommand(InstallSelectedAsync, () => SelectedSearchCount > 0);
        UpdateSelectedCommand = new AsyncRelayCommand(UpdateSelectedAsync, () => SelectedUpdateCount > 0);
        RefreshCommand = new AsyncRelayCommand(RefreshCurrentTabAsync, () => !IsBusy);
        ClearFinishedCommand = new RelayCommand(() => _queue.ClearFinished());
        GetWinGetCommand = new RelayCommand(() => _launcher.OpenUri(AppInstallerStoreLink));

        _catalog = PopularApps.All
            .Select(app =>
            {
                var item = new CatalogItemViewModel(app, new AsyncRelayCommand(() => RequestAsync(SoftwareOperationKind.Install, [app.ToPackage()])));
                item.SelectionChanged += (_, _) => OnSelectionChanged();
                return item;
            })
            .ToList();
        Categories = [new CategoryOption(null, "All"), .. Enum.GetValues<AppCategory>().Select(c => new CategoryOption(c, PopularApps.DisplayName(c)))];
        _selectedCategory = Categories[0];
        ClearSearchCommand = new RelayCommand(ClearSearch);
        ApplyCategory();

        _queue.OperationCompleted += (_, _) => OnOperationCompleted();
    }

    public IReadOnlyList<CategoryOption> Categories { get; }

    /// <summary>The Updates tab: app updates with pinning, Windows and driver updates (the former Update Center).</summary>
    public UpdateCenterViewModel? UpdateCenter { get; }

    public bool HasUpdateCenter => UpdateCenter is not null;

    public bool HasNoUpdateCenter => UpdateCenter is null;

    public string? CurrentSection => null;

    public void ShowSection(string sectionId)
    {
        if (string.Equals(sectionId, ModuleIds.Updates, StringComparison.OrdinalIgnoreCase))
        {
            SelectedTab = SoftwareTab.Updates;
        }
    }

    public ObservableCollection<CatalogItemViewModel> CatalogItems { get; } = new();

    public IRelayCommand ClearSearchCommand { get; }

    public CategoryOption SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (value is not null && SetProperty(ref _selectedCategory, value))
            {
                ApplyCategory();
            }
        }
    }

    /// <summary>The catalog is shown until a search has been run; clearing the search brings it back.</summary>
    public bool IsShowingCatalog => !_hasSearched;

    public IAsyncRelayCommand SearchCommand { get; }

    public IAsyncRelayCommand InstallSelectedCommand { get; }

    public IAsyncRelayCommand UpdateSelectedCommand { get; }

    public IAsyncRelayCommand RefreshCommand { get; }

    public IRelayCommand ClearFinishedCommand { get; }

    public IRelayCommand GetWinGetCommand { get; }

    public ObservableCollection<PackageItemViewModel> SearchResults { get; } = new();

    public ObservableCollection<PackageItemViewModel> Installed { get; } = new();

    public ObservableCollection<PackageItemViewModel> Updates { get; } = new();

    public ObservableCollection<HistoryItemViewModel> History { get; } = new();

    public ObservableCollection<QueueItemViewModel> Queue => _queue.Items;

    public SoftwareTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value))
            {
                Message = null;
                _ = EnsureTabLoadedAsync();
            }
        }
    }

    public bool? IsWinGetAvailable
    {
        get => _isWinGetAvailable;
        private set
        {
            if (SetProperty(ref _isWinGetAvailable, value))
            {
                OnPropertyChanged(nameof(CanUseWinGet));
                OnPropertyChanged(nameof(IsWinGetMissing));
                SearchCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool CanUseWinGet => IsWinGetAvailable == true;

    public bool IsWinGetMissing => IsWinGetAvailable == false;

    public string WinGetStatus { get => _winGetStatus; private set => SetProperty(ref _winGetStatus, value); }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value ?? string.Empty))
            {
                SearchCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string InstalledFilter
    {
        get => _installedFilter;
        set
        {
            if (SetProperty(ref _installedFilter, value ?? string.Empty))
            {
                ApplyInstalledFilter();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                SearchCommand.NotifyCanExecuteChanged();
                RefreshCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Information or error text for the current tab (empty results, failures).</summary>
    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public int SelectedSearchCount => SearchResults.Count(p => p.IsSelected) + _catalog.Count(c => c.IsSelected);

    public int SelectedUpdateCount => Updates.Count(p => p.IsSelected);

    public string InstalledSummary => _allInstalled.Count == 0
        ? string.Empty
        : $"{Installed.Count} of {_allInstalled.Count} shown · {_allInstalled.Count(p => p.Package.IsFromRepository)} managed by WinGet";

    public void OnNavigatedTo()
    {
        if (IsWinGetAvailable is null)
        {
            _ = CheckWinGetAsync();
        }

        if (!_iconsRequested)
        {
            _iconsRequested = true;
            _ = LoadIconsAsync();
        }

        if (SelectedTab == SoftwareTab.Updates)
        {
            UpdateCenter?.OnNavigatedTo();
        }
    }

    /// <summary>Loads catalog icons in the background; tiles keep their letter until an icon arrives.</summary>
    internal async Task LoadIconsAsync()
    {
        var tasks = _catalog.Select(async item =>
        {
            try
            {
                item.IconPath = await _icons.GetIconPathAsync(item.App);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or HttpRequestException)
            {
                _logger.LogDebug(ex, "No icon for {AppId}", item.Id);
            }
        });
        await Task.WhenAll(tasks);
    }

    public void OnNavigatedFrom()
    {
    }

    internal async Task CheckWinGetAsync()
    {
        var version = await _winget.GetVersionAsync();
        IsWinGetAvailable = version is not null;
        WinGetStatus = version is null ? "WinGet not found" : $"WinGet {version}";
        if (version is not null)
        {
            await EnsureTabLoadedAsync();
            await RefreshInstalledMarksAsync();
        }
    }

    internal async Task SearchAsync()
    {
        await RunBusyAsync(async () =>
        {
            var results = await _winget.SearchAsync(SearchQuery);
            Replace(SearchResults, results.Select(p => CreateItem(p, "Install", SoftwareOperationKind.Install, canSelect: true)));
            SetSearched(true);
            OnSelectionChanged();
            Message = results.Count == 0 ? $"No packages match “{SearchQuery.Trim()}”." : null;
        });
    }

    internal async Task LoadInstalledAsync()
    {
        await RunBusyAsync(async () =>
        {
            var packages = await _winget.ListInstalledAsync();
            _allInstalled = packages
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => CreateItem(p, "Uninstall", SoftwareOperationKind.Uninstall, canSelect: false))
                .ToList();
            _installedLoaded = true;
            _installedIds = packages.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            ApplyInstalledMarks();
            ApplyInstalledFilter();
            Message = _allInstalled.Count == 0 ? "WinGet did not report any installed software." : null;
        });
    }

    internal async Task LoadUpdatesAsync()
    {
        await RunBusyAsync(async () =>
        {
            var packages = await _winget.ListUpgradesAsync();
            Replace(Updates, packages.Select(p => CreateItem(p, "Update", SoftwareOperationKind.Upgrade, canSelect: true)));
            OnSelectionChanged();
            _updatesLoaded = true;
            Message = packages.Count == 0 ? "Everything WinGet manages is up to date." : null;
        });
    }

    internal async Task LoadHistoryAsync()
    {
        try
        {
            var records = await _history.GetRecentAsync(100);
            Replace(History, records.Select(r => new HistoryItemViewModel(r)));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Data.Common.DbException)
        {
            _logger.LogError(ex, "Could not read operation history");
            Message = "History could not be read: " + PlainError.Explain(ex);
        }
    }

    internal async Task RequestAsync(SoftwareOperationKind kind, IReadOnlyList<WinGetPackage> packages)
    {
        if (packages.Count == 0)
        {
            return;
        }

        var names = packages.Count <= 4
            ? string.Join(", ", packages.Select(p => p.Name))
            : string.Join(", ", packages.Take(3).Select(p => p.Name)) + $" and {packages.Count - 3} more";

        var (title, body, action, destructive) = kind switch
        {
            SoftwareOperationKind.Install => (
                packages.Count == 1 ? $"Install {packages[0].Name}?" : $"Install {packages.Count} apps?",
                $"{names} will be downloaded from their WinGet source and installed silently. Some installers ask for administrator permission; Windows will show its own prompt.",
                "Install",
                false),
            SoftwareOperationKind.Uninstall => (
                $"Uninstall {packages[0].Name}?",
                $"{names} will be removed from this PC using its own uninstaller. Settings and data it keeps may be deleted, and this cannot be undone by avgstef.",
                "Uninstall",
                true),
            _ => (
                packages.Count == 1 ? $"Update {packages[0].Name}?" : $"Update {packages.Count} apps?",
                $"{names} will be updated to the newest version from WinGet. Close these apps first; some updates may need a restart, which avgstef never forces.",
                "Update",
                false),
        };

        if (!await _confirm.ConfirmAsync(title, body, action, destructive))
        {
            return;
        }

        foreach (var package in packages)
        {
            _queue.Enqueue(kind, package);
        }

        SelectedTab = SoftwareTab.Activity;
    }

    private PackageItemViewModel CreateItem(WinGetPackage package, string actionText, SoftwareOperationKind kind, bool canSelect)
    {
        var item = new PackageItemViewModel(package, actionText, new AsyncRelayCommand(() => RequestAsync(kind, [package])), canSelect);
        item.SelectionChanged += (_, _) => OnSelectionChanged();
        return item;
    }

    private Task InstallSelectedAsync()
        => RequestAsync(
            SoftwareOperationKind.Install,
            SearchResults.Where(p => p.IsSelected).Select(p => p.Package)
                .Concat(_catalog.Where(c => c.IsSelected).Select(c => c.App.ToPackage()))
                .DistinctBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                .ToList());

    private void ClearSearch()
    {
        SearchQuery = string.Empty;
        SearchResults.Clear();
        Message = null;
        SetSearched(false);
        OnSelectionChanged();
    }

    private void SetSearched(bool value)
    {
        _hasSearched = value;
        OnPropertyChanged(nameof(IsShowingCatalog));
    }

    private void ApplyCategory()
    {
        var category = SelectedCategory.Category;
        Replace(CatalogItems, category is null ? _catalog : _catalog.Where(c => c.App.Category == category));
    }

    /// <summary>Marks catalog apps that are already installed (one background <c>winget list</c>).</summary>
    internal async Task RefreshInstalledMarksAsync()
    {
        if (_installedIdsLoading || !CanUseWinGet)
        {
            return;
        }

        _installedIdsLoading = true;
        try
        {
            var installed = await _winget.ListInstalledAsync();
            _installedIds = installed.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            ApplyInstalledMarks();
        }
        catch (Exception ex) when (ex is WinGetException or IOException or InvalidOperationException)
        {
            // Marks are a convenience; installs are still checked by WinGet itself.
            _logger.LogInformation(ex, "Could not mark installed catalog apps");
        }
        finally
        {
            _installedIdsLoading = false;
        }
    }

    private void ApplyInstalledMarks()
    {
        foreach (var item in _catalog)
        {
            item.IsInstalled = _installedIds.Contains(item.Id);
        }
    }

    private Task UpdateSelectedAsync()
        => RequestAsync(SoftwareOperationKind.Upgrade, Updates.Where(p => p.IsSelected).Select(p => p.Package).ToList());

    private Task RefreshCurrentTabAsync() => SelectedTab switch
    {
        SoftwareTab.Installed => LoadInstalledAsync(),
        SoftwareTab.Updates => UpdateCenter is { } center ? center.CheckAllCommand.ExecuteAsync(null) : LoadUpdatesAsync(),
        SoftwareTab.Activity => LoadHistoryAsync(),
        _ => CheckWinGetAsync(),
    };

    private async Task EnsureTabLoadedAsync()
    {
        if (SelectedTab == SoftwareTab.Activity)
        {
            await LoadHistoryAsync();
            return;
        }

        if (SelectedTab == SoftwareTab.Updates && UpdateCenter is not null)
        {
            UpdateCenter.OnNavigatedTo();
            return;
        }

        if (!CanUseWinGet)
        {
            return;
        }

        if (SelectedTab == SoftwareTab.Installed && !_installedLoaded)
        {
            await LoadInstalledAsync();
        }
        else if (SelectedTab == SoftwareTab.Updates && !_updatesLoaded)
        {
            await LoadUpdatesAsync();
        }
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        Message = null;
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is WinGetException or ArgumentException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Software Manager action failed");
            Message = PlainError.Explain(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyInstalledFilter()
    {
        var filter = InstalledFilter.Trim();
        var matches = filter.Length == 0
            ? _allInstalled
            : _allInstalled.Where(p => p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                                       || p.Id.Contains(filter, StringComparison.OrdinalIgnoreCase));
        Replace(Installed, matches);
        OnPropertyChanged(nameof(InstalledSummary));
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedSearchCount));
        OnPropertyChanged(nameof(SelectedUpdateCount));
        InstallSelectedCommand.NotifyCanExecuteChanged();
        UpdateSelectedCommand.NotifyCanExecuteChanged();
    }

    private void OnOperationCompleted()
    {
        // Lists are re-read lazily the next time their tab opens.
        _installedLoaded = false;
        _updatesLoaded = false;
        _ = RefreshInstalledMarksAsync();
        if (SelectedTab == SoftwareTab.Activity)
        {
            _ = LoadHistoryAsync();
        }
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
