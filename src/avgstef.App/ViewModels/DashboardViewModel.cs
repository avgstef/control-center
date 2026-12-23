using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Formatting;
using avgstef.Core.Modules;
using avgstef.Core.Notifications;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>
/// The dashboard. Every number shown comes from a real reading; anything not measured yet is labelled
/// "Measuring…", "Unavailable" or listed as planned, never estimated.
/// </summary>
public sealed class DashboardViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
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
                new("Health", "—", "Icon.Shield"),
                new("Uptime", "—", "Icon.Clock"),
                new("Running as", "—", "Icon.Shield"),
                new("Battery", "—", "Icon.Battery"),
                ];
                PropertyChanged += (_, _) => RefreshHeroStats();
                RefreshHeroStats();
            }

            return _heroStats;
        }
    }

    private void RefreshHeroStats()
    {
        if (_heroStats is null)
        {
            return;
        }

        _heroStats[0].Value = StatusLevel == HealthLevel.Healthy ? "Good" : "Check";
        _heroStats[0].Hint = StatusTitle;
        _heroStats[1].Value = HeroStat.Show(UptimeText);
        _heroStats[2].Value = HeroStat.Show(PrivilegeText);
        _heroStats[3].Value = HeroStat.Show(BatteryText);
    }

    public const int RecentActivityCount = 6;

    private readonly ISystemInfoProvider _systemInfo;
    private readonly LiveMonitorService _monitor;
    private readonly IActivityLog _activity;
    private readonly IShellLauncher _launcher;
    private readonly INotificationService _notifications;
    private readonly IAppPaths _paths;
    private readonly IUiDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly InventoryService _inventory;
    private readonly INavigationService _navigation;

    private bool _staticLoaded;
    private bool _isActive;
    private IReadOnlyList<DriveSnapshot> _drives = [];

    private string _greeting = string.Empty;
    private string _machineName = string.Empty;
    private string _osTitle = string.Empty;
    private string _osDetail = string.Empty;
    private string? _compatibilityMessage;
    private bool _hasCompatibilityWarning;
    private string _processorName = string.Empty;
    private string _processorDetail = string.Empty;
    private string _cpuUsageText = "Measuring…";
    private double[] _cpuHistory = [];
    private string _memoryUsageText = "Measuring…";
    private string _memoryDetail = string.Empty;
    private double[] _memoryHistory = [];
    private string _networkDownText = "Measuring…";
    private string _networkUpText = "Measuring…";
    private double[] _networkHistory = [];
    private string _batteryText = "Checking…";
    private string _batteryDetail = string.Empty;
    private string _uptimeText = "—";
    private string _privilegeText = string.Empty;
    private string _statusTitle = "Checking…";
    private string _statusDetail = string.Empty;
    private HealthLevel _statusLevel = HealthLevel.Healthy;
    private string _storageSummary = string.Empty;
    private string _graphicsSummary = "Detecting graphics…";

    public DashboardViewModel(
        ISystemInfoProvider systemInfo,
        LiveMonitorService monitor,
        IActivityLog activity,
        IShellLauncher launcher,
        INotificationService notifications,
        IAppPaths paths,
        IUiDispatcher dispatcher,
        TimeProvider time,
        InventoryService inventory,
        INavigationService navigation)
    {
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        OpenHardwareDetailsCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Monitoring));

        RefreshStorageCommand = new RelayCommand(RefreshStorage);

        QuickActions =
        [
            CreateToolAction("Windows Settings", "Open the Settings app", "Icon.Sliders", SystemTool.WindowsSettings),
            CreateToolAction("Windows Update", "Check updates in Settings", "Icon.Download", SystemTool.WindowsUpdateSettings),
            CreateToolAction("Installed apps", "Review installed software", "Icon.Package", SystemTool.InstalledApps),
            CreateToolAction("Task Manager", "Processes and startup apps", "Icon.Pulse", SystemTool.TaskManager),
            CreateToolAction("Device Manager", "Devices and drivers", "Icon.Plug", SystemTool.DeviceManager),
            CreateToolAction("Disk Cleanup", "Windows' own cleanup tool", "Icon.Sparkle", SystemTool.DiskCleanup),
            new QuickActionViewModel("avgstef logs", "Open the diagnostic log folder", "Icon.Folder", new RelayCommand(OpenLogFolder)),
        ];

        _activity.EntryRecorded += OnActivityRecorded;
    }

    public IReadOnlyList<QuickActionViewModel> QuickActions { get; }

    public ObservableCollection<DriveItemViewModel> Drives { get; } = new();

    public ObservableCollection<ActivityItemViewModel> RecentActivity { get; } = new();

    public IRelayCommand RefreshStorageCommand { get; }

    public IRelayCommand OpenHardwareDetailsCommand { get; }

    public string GraphicsSummary { get => _graphicsSummary; private set => SetProperty(ref _graphicsSummary, value); }

    public string Greeting { get => _greeting; private set => SetProperty(ref _greeting, value); }

    public string MachineName { get => _machineName; private set => SetProperty(ref _machineName, value); }

    public string OsTitle { get => _osTitle; private set => SetProperty(ref _osTitle, value); }

    public string OsDetail { get => _osDetail; private set => SetProperty(ref _osDetail, value); }

    public string? CompatibilityMessage { get => _compatibilityMessage; private set => SetProperty(ref _compatibilityMessage, value); }

    public bool HasCompatibilityWarning { get => _hasCompatibilityWarning; private set => SetProperty(ref _hasCompatibilityWarning, value); }

    public string ProcessorName { get => _processorName; private set => SetProperty(ref _processorName, value); }

    public string ProcessorDetail { get => _processorDetail; private set => SetProperty(ref _processorDetail, value); }

    public string CpuUsageText { get => _cpuUsageText; private set => SetProperty(ref _cpuUsageText, value); }

    public double[] CpuHistory { get => _cpuHistory; private set => SetProperty(ref _cpuHistory, value); }

    public string MemoryUsageText { get => _memoryUsageText; private set => SetProperty(ref _memoryUsageText, value); }

    public string MemoryDetail { get => _memoryDetail; private set => SetProperty(ref _memoryDetail, value); }

    public double[] MemoryHistory { get => _memoryHistory; private set => SetProperty(ref _memoryHistory, value); }

    public string NetworkDownText { get => _networkDownText; private set => SetProperty(ref _networkDownText, value); }

    public string NetworkUpText { get => _networkUpText; private set => SetProperty(ref _networkUpText, value); }

    public double[] NetworkHistory { get => _networkHistory; private set => SetProperty(ref _networkHistory, value); }

    public string BatteryText { get => _batteryText; private set => SetProperty(ref _batteryText, value); }

    public string BatteryDetail { get => _batteryDetail; private set => SetProperty(ref _batteryDetail, value); }

    public string UptimeText { get => _uptimeText; private set => SetProperty(ref _uptimeText, value); }

    public string PrivilegeText { get => _privilegeText; private set => SetProperty(ref _privilegeText, value); }

    public string StatusTitle { get => _statusTitle; private set => SetProperty(ref _statusTitle, value); }

    public string StatusDetail { get => _statusDetail; private set => SetProperty(ref _statusDetail, value); }

    public HealthLevel StatusLevel { get => _statusLevel; private set => SetProperty(ref _statusLevel, value); }

    public string StorageSummary { get => _storageSummary; private set => SetProperty(ref _storageSummary, value); }

    public bool HasRecentActivity => RecentActivity.Count > 0;

    public bool HasDrives => Drives.Count > 0;

    public void OnNavigatedTo()
    {
        _isActive = true;
        if (!_staticLoaded)
        {
            LoadStaticInformation();
            _staticLoaded = true;
        }

        Greeting = BuildGreeting(_time.GetLocalNow().Hour);
        RefreshStorage();
        ReloadActivity();

        _monitor.SampleTaken -= OnSampleTaken;
        _monitor.SampleTaken += OnSampleTaken;
        if (_monitor.Latest is { } latest)
        {
            ApplySample(latest);
        }
    }

    public void OnNavigatedFrom()
    {
        _isActive = false;
        _monitor.SampleTaken -= OnSampleTaken;
    }

    internal static string BuildGreeting(int hour) => hour switch
    {
        >= 5 and < 12 => "Good morning",
        >= 12 and < 18 => "Good afternoon",
        _ => "Good evening",
    };

    internal void ApplySample(PerformanceSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var culture = CultureInfo.CurrentCulture;

        CpuUsageText = sample.CpuUsagePercent is { } cpu
            ? cpu.ToString("0", culture) + "%"
            : "Measuring…";
        CpuHistory = _monitor.CpuHistory;

        if (sample.Memory is { } memory)
        {
            MemoryUsageText = memory.UsagePercent.ToString("0", culture) + "%";
            MemoryDetail = $"{ByteFormatter.Format(memory.UsedBytes)} of {ByteFormatter.Format(memory.TotalBytes)} in use";
        }
        else
        {
            MemoryUsageText = "Unavailable";
            MemoryDetail = "Windows did not report memory status.";
        }

        MemoryHistory = _monitor.MemoryHistory;

        if (sample.Network is { } network)
        {
            NetworkDownText = ByteFormatter.FormatRate(network.ReceivedBytesPerSecond);
            NetworkUpText = ByteFormatter.FormatRate(network.SentBytesPerSecond);
        }
        else
        {
            NetworkDownText = "Measuring…";
            NetworkUpText = "Measuring…";
        }

        NetworkHistory = _monitor.ReceivedHistory;

        (BatteryText, BatteryDetail) = DescribeBattery(sample.Battery);
        UptimeText = DurationFormatter.FormatUptime(_systemInfo.GetUptime());
        UpdateHealth(sample.Memory);
    }

    internal static (string Title, string Detail) DescribeBattery(BatteryStatus battery)
    {
        ArgumentNullException.ThrowIfNull(battery);
        return battery.Presence switch
        {
            BatteryPresence.NotPresent => ("No battery", "This PC runs on mains power."),
            BatteryPresence.Unknown => ("Unknown", "Windows did not report battery status."),
            _ => (
                battery.ChargePercent is { } percent ? percent.ToString(CultureInfo.CurrentCulture) + "%" : "Charge unknown",
                battery.IsCharging ? "Charging"
                    : battery.IsOnAcPower == true ? "Plugged in"
                    : battery.IsOnAcPower == false ? "On battery"
                    : "Power source unknown"),
        };
    }

    private void LoadStaticInformation()
    {
        MachineName = _systemInfo.MachineName;

        var os = _systemInfo.GetOperatingSystem();
        OsTitle = os.ProductName;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(os.DisplayVersion))
        {
            parts.Add("Version " + os.DisplayVersion);
        }

        parts.Add("Build " + os.BuildLabel);
        parts.Add(os.Architecture);
        OsDetail = string.Join(" · ", parts);

        var compatibility = WindowsCompatibility.Assess(os);
        HasCompatibilityWarning = compatibility.Level != CompatibilityLevel.Supported;
        CompatibilityMessage = HasCompatibilityWarning ? compatibility.Summary : null;

        var processor = _systemInfo.GetProcessor();
        ProcessorName = processor.Name;
        ProcessorDetail = string.Create(CultureInfo.CurrentCulture, $"{processor.LogicalProcessorCount} logical processors");

        PrivilegeText = _systemInfo.IsProcessElevated() ? "Administrator" : "Standard user";
        _ = LoadGraphicsSummaryAsync();
    }

    private async Task LoadGraphicsSummaryAsync()
    {
        try
        {
            var inventory = await _inventory.GetAsync();
            GraphicsSummary = DescribeGraphics(inventory.Graphics);
        }
        catch (Exception ex)
        {
            GraphicsSummary = "Graphics adapters could not be read";
            _activity.Record(ActivitySeverity.Warning, "Hardware details could not be read", PlainError.Explain(ex));
        }
    }

    internal static string DescribeGraphics(IReadOnlyList<GraphicsAdapter> adapters)
    {
        // Skip Windows' fallback and remote-session adapters when a real one is present.
        var real = adapters.Where(a => !a.Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)
                                       && !a.Name.Contains("Remote Display", StringComparison.OrdinalIgnoreCase)).ToList();
        var shown = real.Count > 0 ? real : adapters.ToList();
        return shown.Count == 0 ? "No graphics adapter reported" : string.Join(" + ", shown.Select(a => a.Name));
    }

    private void RefreshStorage()
    {
        _drives = _systemInfo.GetFixedDrives();
        Drives.Clear();
        foreach (var drive in _drives)
        {
            Drives.Add(new DriveItemViewModel(drive));
        }

        var total = _drives.Sum(d => d.TotalBytes);
        var free = _drives.Sum(d => d.FreeBytes);
        StorageSummary = _drives.Count == 0
            ? "No fixed drives could be read."
            : $"{ByteFormatter.Format(free)} free of {ByteFormatter.Format(total)} across {_drives.Count} drive{(_drives.Count == 1 ? string.Empty : "s")}";

        OnPropertyChanged(nameof(HasDrives));
        UpdateHealth(_monitor.Latest?.Memory);
    }

    private void UpdateHealth(MemoryStatus? memory)
    {
        var summary = HealthEvaluator.Evaluate(memory, _drives);
        StatusLevel = summary.Level;
        if (summary.Level == HealthLevel.Healthy)
        {
            StatusTitle = "All monitored metrics look healthy";
            StatusDetail = "Based on memory and storage readings. More checks arrive with later modules.";
        }
        else
        {
            StatusTitle = summary.Findings.Count == 1 ? "1 item needs attention" : $"{summary.Findings.Count} items need attention";
            StatusDetail = string.Join(" ", summary.Findings);
        }
    }

    private void ReloadActivity()
    {
        RecentActivity.Clear();
        foreach (var entry in _activity.GetRecent(RecentActivityCount))
        {
            RecentActivity.Add(new ActivityItemViewModel(entry));
        }

        OnPropertyChanged(nameof(HasRecentActivity));
    }

    private void OnActivityRecorded(object? sender, ActivityEntry entry)
    {
        _dispatcher.Post(() =>
        {
            if (_isActive)
            {
                ReloadActivity();
            }
        });
    }

    private void OnSampleTaken(object? sender, PerformanceSample sample) => ApplySample(sample);

    private QuickActionViewModel CreateToolAction(string title, string description, string iconKey, SystemTool tool)
        => new(title, description, iconKey, new RelayCommand(() => RunTool(title, tool)));

    private void RunTool(string title, SystemTool tool) => ReportResult(title, _launcher.Launch(tool));

    private void OpenLogFolder() => ReportResult("avgstef logs", _launcher.OpenFolder(_paths.LogDirectory));

    private void ReportResult(string title, OperationResult result)
    {
        if (result.Succeeded)
        {
            _activity.Record(ActivitySeverity.Info, result.Message);
            return;
        }

        _activity.Record(ActivitySeverity.Error, $"Could not open {title}", result.Message);
        _notifications.Post(NotificationSeverity.Error, $"Could not open {title}", result.Message);
    }
}

public sealed class QuickActionViewModel
{
    public QuickActionViewModel(string title, string description, string iconKey, IRelayCommand command)
    {
        Title = title;
        Description = description;
        IconKey = iconKey;
        Command = command ?? throw new ArgumentNullException(nameof(command));
    }

    public string Title { get; }

    public string Description { get; }

    public string IconKey { get; }

    public IRelayCommand Command { get; }
}

public sealed class DriveItemViewModel
{
    public DriveItemViewModel(DriveSnapshot drive)
    {
        Drive = drive ?? throw new ArgumentNullException(nameof(drive));
    }

    public DriveSnapshot Drive { get; }

    public string Name => Drive.RootPath.TrimEnd('\\');

    public string Label => string.IsNullOrWhiteSpace(Drive.VolumeLabel) ? "Local Disk" : Drive.VolumeLabel;

    public string FileSystem => Drive.FileSystem;

    public double UsagePercent => Drive.UsagePercent;

    public string UsageText => $"{ByteFormatter.Format(Drive.UsedBytes)} used of {ByteFormatter.Format(Drive.TotalBytes)}";

    public string FreeText => $"{ByteFormatter.Format(Drive.FreeBytes)} free";

    public bool IsLow => Drive.TotalBytes > 0 && Drive.FreePercent < HealthEvaluator.LowDiskFreePercent;
}

public sealed class ActivityItemViewModel
{
    public ActivityItemViewModel(ActivityEntry entry)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
    }

    public ActivityEntry Entry { get; }

    public string Title => Entry.Title;

    public string? Detail => Entry.Detail;

    public bool HasDetail => !string.IsNullOrWhiteSpace(Entry.Detail);

    public ActivitySeverity Severity => Entry.Severity;

    public string TimeText => Entry.Timestamp.ToString("T", CultureInfo.CurrentCulture);
}
