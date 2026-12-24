using avgstef.Core.Formatting;
using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Drivers;
using avgstef.Core.Modules;
using avgstef.Core.SystemInfo;
using avgstef.Core.Updates;
using avgstef.Modules.Recovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public sealed class DriverItemViewModel
{
    public DriverItemViewModel(DriverInfo driver, DateTimeOffset now)
    {
        Driver = driver;
        // Drivers that come with Windows all carry the same date from 2006, whatever their real age.
        var age = driver.IsInbox ? null : driver.AgeYears(now);
        AgeText = age switch
        {
            null => null,
            >= 5 => $"{age} years old",
            _ => null,
        };
    }

    public DriverInfo Driver { get; }

    public string Name => Driver.DeviceName;

    public string DeviceClass => Driver.DeviceClass;

    public string Provider => Driver.Provider ?? "Unknown provider";

    public string Version => Driver.Version ?? "—";

    public string DateText => Driver.IsInbox ? "Comes with Windows" : Driver.Date?.ToString("d", CultureInfo.CurrentCulture) ?? "—";

    public string? AgeText { get; }

    public bool IsUnsigned => Driver.IsSigned == false;

    public bool IsThirdParty => !Driver.IsInbox;

    public string IconKey => Driver.DeviceClass switch
    {
        "Display" => "Icon.Gpu",
        "Network" or "Bluetooth" => "Icon.Network",
        "Sound" or "Audio endpoints" => "Icon.Pulse",
        "Disk drives" or "Storage controllers" or "Volumes" => "Icon.Storage",
        "Processors" => "Icon.Cpu",
        "Monitors" => "Icon.Monitor",
        "USB" => "Icon.Plug",
        _ => "Icon.Sliders",
    };

    public IReadOnlyList<InfoRow> Details =>
    [
        new("Class", Driver.DeviceClass),
        new("Provider", Provider),
        new("Manufacturer", Driver.Manufacturer ?? "—"),
        new("Version", Version),
        new("Date", DateText),
        new("Signed", Driver.IsSigned switch { true => "Yes", false => "No", _ => "Not reported" }),
        new("INF file", Driver.InfName ?? "—"),
        new("Hardware ID", Driver.HardwareId ?? "—"),
        new("Device instance", Driver.DeviceId ?? "—"),
    ];
}

public sealed class DriverClassFilter : ObservableObject
{
    private bool _isSelected;

    public DriverClassFilter(string name, int count, Action<DriverClassFilter> select)
    {
        Name = name;
        Count = count;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public string Name { get; }

    public int Count { get; }

    public string Label => $"{Name} · {Count.ToString(CultureInfo.CurrentCulture)}";

    public IRelayCommand SelectCommand { get; }

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>
/// Drivers: every installed driver with version, date, provider and hardware IDs, devices with problems, driver updates
/// offered by Windows Update, and driver backup. avgstef never downloads drivers from unofficial sources and never
/// touches firmware or the BIOS.
/// </summary>
public sealed class DriversViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
{
    private const string AllClasses = "All devices";
    private const string ThirdPartyOnly = "Third-party";

    private readonly IDriverInventory _inventory;
    private readonly RecoveryService _recovery;
    private readonly UpdateCenterService _updates;
    private readonly IElevationService _elevation;
    private readonly IShellLauncher _launcher;
    private readonly IConfirmationService _confirm;
    private readonly INavigationService _navigation;
    private readonly IActivityLog _activity;
    private readonly TimeProvider _time;
    private readonly ILogger<DriversViewModel> _logger;
    private readonly HeroStat[] _heroStats =
    [
        new("Drivers", "—", "Icon.Plug"),
        new("Problems", "—", "Icon.Warning"),
        new("Third-party", "—", "Icon.Package"),
        new("Driver updates", "—", "Icon.Download"),
    ];

    private IReadOnlyList<DriverItemViewModel> _all = [];
    private bool _isLoading;
    private bool _isBusy;
    private bool _loaded;
    private string? _message;
    private string _searchText = string.Empty;
    private bool _showInbox;
    private string _selectedClass = AllClasses;
    private DriverItemViewModel? _selected;
    private IReadOnlyList<ProblemDevice> _problems = [];
    private IReadOnlyList<WindowsUpdateItem> _driverUpdates = [];

    public DriversViewModel(
        IDriverInventory inventory,
        RecoveryService recovery,
        UpdateCenterService updates,
        IElevationService elevation,
        IShellLauncher launcher,
        IConfirmationService confirm,
        INavigationService navigation,
        IActivityLog activity,
        TimeProvider time,
        ILogger<DriversViewModel> logger)
    {
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsLoading);
        BackupCommand = new AsyncRelayCommand(BackupAsync, () => IsElevated && !IsBusy);
        CheckUpdatesCommand = new AsyncRelayCommand(CheckDriverUpdatesAsync, () => !_updates.IsCheckingWindows);
        OpenDeviceManagerCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.DeviceManager).Message);
        OpenOptionalUpdatesCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.OptionalUpdates).Message);
        OpenRecoveryCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Recovery));
        RestartAsAdminCommand = new AsyncRelayCommand(RestartAsAdminAsync);
        CopyCommand = new RelayCommand<string>(Copy);
        _updates.Changed += (_, _) => SyncDriverUpdates();
    }

    public IReadOnlyList<HeroStat> HeroStats => _heroStats;

    public ObservableCollection<DriverItemViewModel> Drivers { get; } = [];

    public ObservableCollection<DriverClassFilter> Classes { get; } = [];

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand BackupCommand { get; }

    public IAsyncRelayCommand CheckUpdatesCommand { get; }

    public IRelayCommand OpenDeviceManagerCommand { get; }

    public IRelayCommand OpenOptionalUpdatesCommand { get; }

    public IRelayCommand OpenRecoveryCommand { get; }

    public IAsyncRelayCommand RestartAsAdminCommand { get; }

    public IRelayCommand<string> CopyCommand { get; }

    public bool IsElevated => _elevation.IsElevated;

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                RefreshCommand.NotifyCanExecuteChanged();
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
                BackupCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    /// <summary>Also lists the drivers that are part of Windows. They are updated with Windows, so nothing is to do there.</summary>
    public bool ShowInbox
    {
        get => _showInbox;
        set
        {
            if (SetProperty(ref _showInbox, value))
            {
                ApplyFilter();
            }
        }
    }

    public string InboxText => $"Also show {Core.Formatting.Amount.Of(_all.Count(d => d.Driver.IsInbox), "driver")} that {Core.Formatting.Amount.Is(_all.Count(d => d.Driver.IsInbox), "comes", "come")} with Windows";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    }

    public DriverItemViewModel? SelectedDriver
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => _selected is not null;

    public IReadOnlyList<ProblemDevice> Problems
    {
        get => _problems;
        private set
        {
            if (SetProperty(ref _problems, value))
            {
                OnPropertyChanged(nameof(HasProblems));
                OnPropertyChanged(nameof(ProblemSummary));
            }
        }
    }

    public bool HasProblems => _problems.Count > 0;

    public string ProblemSummary => _problems.Count switch
    {
        0 => "Windows reports no problems with your devices.",
        1 => "1 device needs attention.",
        _ => $"{_problems.Count} devices need attention.",
    };

    public IReadOnlyList<WindowsUpdateItem> DriverUpdates
    {
        get => _driverUpdates;
        private set
        {
            if (SetProperty(ref _driverUpdates, value))
            {
                OnPropertyChanged(nameof(DriverUpdateSummary));
            }
        }
    }

    public string DriverUpdateSummary => _updates.IsCheckingWindows
        ? "Asking Windows Update…"
        : _updates.WindowsError is { } error
            ? error
            : _updates.WindowsScan is null
                ? "Not checked yet. Windows Update is the official source for driver updates from your PC's manufacturers."
                : _driverUpdates.Count == 0
                    ? "Windows Update has no driver updates for this PC right now."
                    : $"Windows Update offers {Amount.Of(_driverUpdates.Count, "driver update")}. Install them in Optional updates.";

    public string ResultText => _all.Count == 0 ? string.Empty : $"Showing {Drivers.Count.ToString(CultureInfo.CurrentCulture)} of {_all.Count.ToString(CultureInfo.CurrentCulture)} drivers";

    public void OnNavigatedTo()
    {
        SyncDriverUpdates();
        if (!_loaded)
        {
            _loaded = true;
            _ = LoadAsync();
        }
    }

    public void OnNavigatedFrom()
    {
    }

    internal async Task LoadAsync()
    {
        IsLoading = true;
        Message = null;
        try
        {
            var driversTask = _inventory.GetDriversAsync();
            var problemsTask = _inventory.GetProblemDevicesAsync();
            var now = _time.GetUtcNow();
            var drivers = await driversTask;
            _all = drivers.Select(d => new DriverItemViewModel(d, now)).ToList();
            try
            {
                Problems = await problemsTask;
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Reading problem devices failed");
                Problems = [];
            }

            BuildClasses();
            ApplyFilter();
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Listing drivers failed");
            Message = "Windows did not list the drivers: " + PlainError.Explain(ex);
        }
        finally
        {
            IsLoading = false;
            UpdateHero();
        }
    }

    private void BuildClasses()
    {
        Classes.Clear();
        Classes.Add(new DriverClassFilter(AllClasses, _all.Count, SelectClass));
        Classes.Add(new DriverClassFilter(ThirdPartyOnly, _all.Count(d => d.IsThirdParty), SelectClass));
        foreach (var group in _all.GroupBy(d => d.DeviceClass).OrderByDescending(g => g.Count()).Take(12))
        {
            Classes.Add(new DriverClassFilter(group.Key, group.Count(), SelectClass));
        }

        if (Classes.All(c => c.Name != _selectedClass))
        {
            _selectedClass = AllClasses;
        }

        foreach (var filter in Classes)
        {
            filter.IsSelected = filter.Name == _selectedClass;
        }

        OnPropertyChanged(nameof(SelectedClassFilter));
    }

    /// <summary>The device class shown in the filter drop-down; setting it filters the list.</summary>
    public DriverClassFilter? SelectedClassFilter
    {
        get => Classes.FirstOrDefault(c => c.IsSelected);
        set
        {
            if (value is not null && value.Name != _selectedClass)
            {
                SelectClass(value);
            }
        }
    }

    private void SelectClass(DriverClassFilter filter)
    {
        _selectedClass = filter.Name;
        foreach (var item in Classes)
        {
            item.IsSelected = item == filter;
        }

        OnPropertyChanged(nameof(SelectedClassFilter));
        ApplyFilter();
    }

    internal void ApplyFilter()
    {
        var query = _searchText.Trim();
        IEnumerable<DriverItemViewModel> items = _all;
        if (_selectedClass == ThirdPartyOnly)
        {
            items = items.Where(d => d.IsThirdParty);
        }
        else if (_selectedClass != AllClasses)
        {
            items = items.Where(d => d.DeviceClass == _selectedClass);
        }

        // Whoever searches or picks a kind of device wants to see all of them.
        if (!_showInbox && query.Length == 0 && _selectedClass == AllClasses)
        {
            items = items.Where(d => !d.Driver.IsInbox);
        }

        if (query.Length > 0)
        {
            items = items.Where(d => d.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || d.Provider.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || (d.Driver.HardwareId?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        Drivers.Clear();
        foreach (var item in items)
        {
            Drivers.Add(item);
        }

        if (_selected is not null && !Drivers.Contains(_selected))
        {
            SelectedDriver = null;
        }

        OnPropertyChanged(nameof(ResultText));
        OnPropertyChanged(nameof(InboxText));
    }

    private async Task CheckDriverUpdatesAsync()
    {
        CheckUpdatesCommand.NotifyCanExecuteChanged();
        await _updates.CheckWindowsAsync();
        CheckUpdatesCommand.NotifyCanExecuteChanged();
    }

    private void SyncDriverUpdates()
    {
        DriverUpdates = _updates.WindowsScan?.Updates.Where(u => u.Kind == WindowsUpdateKind.Driver).ToList() ?? [];
        OnPropertyChanged(nameof(DriverUpdateSummary));
        CheckUpdatesCommand.NotifyCanExecuteChanged();
        UpdateHero();
    }

    private async Task BackupAsync()
    {
        if (!await _confirm.ConfirmAsync("Back up drivers?", "avgstef exports your third-party driver packages with Windows' pnputil tool into a backup folder. Nothing on your PC changes. This can take a minute.", "Back up drivers"))
        {
            return;
        }

        IsBusy = true;
        Message = "Exporting drivers…";
        try
        {
            var result = await _recovery.BackupDriversAsync();
            Message = result.Message;
            _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, "Driver backup", result.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestartAsAdminAsync()
    {
        if (await _confirm.ConfirmAsync("Restart avgstef as administrator?", "Windows will ask for permission. Driver backups need administrator rights.", "Restart"))
        {
            var result = _elevation.RestartElevated();
            if (!result.Succeeded)
            {
                Message = result.Message;
            }
        }
    }

    private void Copy(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "—")
        {
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(text);
            Message = "Copied to the clipboard.";
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Message = "The clipboard is busy: " + PlainError.Explain(ex);
        }
    }

    private void UpdateHero()
    {
        var culture = CultureInfo.CurrentCulture;
        _heroStats[0].Value = _all.Count == 0 ? "—" : _all.Count.ToString(culture);
        _heroStats[1].Value = _problems.Count.ToString(culture);
        _heroStats[2].Value = _all.Count == 0 ? "—" : _all.Count(d => d.IsThirdParty).ToString(culture);
        _heroStats[3].Value = _updates.WindowsScan is null ? "Not checked" : _driverUpdates.Count.ToString(culture);
    }
}
