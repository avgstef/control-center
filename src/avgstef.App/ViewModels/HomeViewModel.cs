using System.IO;
using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Formatting;
using avgstef.Core.Modules;
using avgstef.Core.SystemInfo;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>One module bubble on the home hub, with its position on the hub canvas and its connector line.</summary>
public sealed class HubNodeViewModel
{
    public const double LabelWidth = 120;
    public const double NodeSize = 68;

    public HubNodeViewModel(ModuleDescriptor module, double x, double y, string connectorData, int entranceDelay)
    {
        Module = module ?? throw new ArgumentNullException(nameof(module));
        X = x;
        Y = y;
        ConnectorData = connectorData;
        EntranceDelay = entranceDelay;
    }

    public ModuleDescriptor Module { get; }

    public string Id => Module.Id;

    public string Title => Module.Title;

    public string IconKey => Module.IconKey;

    public bool IsAvailable => Module.IsAvailable;

    public string StatusText => Module.IsAvailable ? "Ready" : $"Phase {Module.RoadmapPhase}";

    public string ToolTip => Module.IsAvailable ? Module.Summary : $"Planned for Phase {Module.RoadmapPhase}. {Module.Summary}";

    /// <summary>Centre of the bubble on the hub canvas.</summary>
    public double X { get; }

    public double Y { get; }

    /// <summary>Top-left of the bubble-plus-label block.</summary>
    public double Left => X - (LabelWidth / 2);

    public double Top => Y - (NodeSize / 2);

    public string ConnectorData { get; }

    public int EntranceDelay { get; }
}

/// <summary>
/// Geometry of the home hub: module bubbles sit on an upper elliptical arc around the central device,
/// each linked to the device by a curved connector. All coordinates are on a fixed canvas that the view scales.
/// </summary>
public static class HubLayout
{
    public const double CanvasWidth = 1120;
    public const double CanvasHeight = 640;
    public const double DeviceTopX = CanvasWidth / 2;
    public const double DeviceTopY = 300;

    // Chosen so that no bubble, label, side card, greeting or status pill overlaps (checked for 10 modules).
    private const double ArcCenterY = 480;
    private const double RadiusX = 500;
    private const double RadiusY = 390;
    private const double StartAngle = 180;
    private const double EndAngle = 360;

    public static IReadOnlyList<HubNodeViewModel> CreateNodes(IReadOnlyList<ModuleDescriptor> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var nodes = new List<HubNodeViewModel>(modules.Count);
        for (var i = 0; i < modules.Count; i++)
        {
            var angle = modules.Count == 1
                ? 270
                : StartAngle + ((EndAngle - StartAngle) * i / (modules.Count - 1));
            var radians = angle * Math.PI / 180;
            var x = Math.Round(DeviceTopX + (RadiusX * Math.Cos(radians)), 1);
            var y = Math.Round(ArcCenterY + (RadiusY * Math.Sin(radians)), 1);

            // Quadratic curve from the top of the device, bowing outward and upward towards the bubble.
            var controlX = (DeviceTopX + x) / 2;
            var controlY = Math.Min(y, DeviceTopY) - 30;
            var data = string.Create(CultureInfo.InvariantCulture,
                $"M{DeviceTopX},{DeviceTopY} Q{controlX:0.#},{controlY:0.#} {x:0.#},{y:0.#}");

            nodes.Add(new HubNodeViewModel(modules[i], x, y, data, 120 + (i * 55)));
        }

        return nodes;
    }
}

/// <summary>
/// The home screen: a calm summary of the PC on a central "device", surrounded by the module hub.
/// Only live, measured values are shown.
/// </summary>
public sealed class HomeViewModel : ObservableObject, IPageLifecycle
{
    private readonly INavigationService _navigation;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly LiveMonitorService _monitor;
    private readonly InventoryService _inventory;
    private readonly TimeProvider _time;

    private bool _staticLoaded;
    private string _greeting = string.Empty;
    private string _machineName = string.Empty;
    private string _windowsLabel = string.Empty;
    private string _graphicsText = "Detecting graphics…";
    private string _processorName = "Detecting processor…";
    private string _processorDetail = string.Empty;
    private string _cpuText = "…";
    private double _cpuPercent;
    private double[] _cpuHistory = [];
    private string _memoryText = "…";
    private double _memoryPercent;
    private string _memoryDetail = string.Empty;
    private string _diskText = "…";
    private double _diskPercent;
    private string _diskDetail = string.Empty;
    private string _uptimeText = "—";
    private string _statusTitle = "Checking…";
    private HealthLevel _statusLevel = HealthLevel.Healthy;
    private IReadOnlyList<DriveSnapshot> _drives = [];

    public HomeViewModel(
        IModuleCatalog catalog,
        INavigationService navigation,
        ISystemInfoProvider systemInfo,
        LiveMonitorService monitor,
        InventoryService inventory,
        TimeProvider time,
        AppearanceState? appearance = null)
    {
        Appearance = appearance ?? new AppearanceState();
        Appearance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppearanceState.DisplayName))
            {
                UpdateGreeting();
            }
        };
        ArgumentNullException.ThrowIfNull(catalog);
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _time = time ?? throw new ArgumentNullException(nameof(time));

        var hubModules = catalog.Modules
            .Where(m => m.Id is not (ModuleIds.Home or ModuleIds.Settings))
            .ToList();
        Nodes = HubLayout.CreateNodes(hubModules);
        ReadyCount = hubModules.Count(m => m.IsAvailable);
        PlannedCount = hubModules.Count - ReadyCount;

        OpenModuleCommand = new RelayCommand<string>(id =>
        {
            if (!string.IsNullOrEmpty(id))
            {
                _navigation.NavigateTo(id);
            }
        });
    }

    public IReadOnlyList<HubNodeViewModel> Nodes { get; }

    public IRelayCommand<string> OpenModuleCommand { get; }

    public int ReadyCount { get; }

    public int PlannedCount { get; }

    public string HubCaption => PlannedCount == 0 ? $"All {ReadyCount} modules ready" : $"{ReadyCount} modules ready · {PlannedCount} on the roadmap";

    public string Greeting { get => _greeting; private set => SetProperty(ref _greeting, value); }

    public string MachineName { get => _machineName; private set => SetProperty(ref _machineName, value); }

    public string WindowsLabel { get => _windowsLabel; private set => SetProperty(ref _windowsLabel, value); }

    public string GraphicsText { get => _graphicsText; private set => SetProperty(ref _graphicsText, value); }

    /// <summary>The processor model, e.g. "AMD Ryzen 7 7800X3D 8-Core Processor".</summary>
    public string ProcessorName { get => _processorName; private set => SetProperty(ref _processorName, value); }

    /// <summary>Cores, threads and maximum clock when Windows reports them.</summary>
    public string ProcessorDetail { get => _processorDetail; private set => SetProperty(ref _processorDetail, value); }

    public string CpuText { get => _cpuText; private set => SetProperty(ref _cpuText, value); }

    public double CpuPercent { get => _cpuPercent; private set => SetProperty(ref _cpuPercent, value); }

    public double[] CpuHistory { get => _cpuHistory; private set => SetProperty(ref _cpuHistory, value); }

    public string MemoryText { get => _memoryText; private set => SetProperty(ref _memoryText, value); }

    public double MemoryPercent { get => _memoryPercent; private set => SetProperty(ref _memoryPercent, value); }

    public string MemoryDetail { get => _memoryDetail; private set => SetProperty(ref _memoryDetail, value); }

    public string DiskText { get => _diskText; private set => SetProperty(ref _diskText, value); }

    public double DiskPercent { get => _diskPercent; private set => SetProperty(ref _diskPercent, value); }

    public string DiskDetail { get => _diskDetail; private set => SetProperty(ref _diskDetail, value); }

    public string UptimeText { get => _uptimeText; private set => SetProperty(ref _uptimeText, value); }

    public string StatusTitle { get => _statusTitle; private set => SetProperty(ref _statusTitle, value); }

    public HealthLevel StatusLevel { get => _statusLevel; private set => SetProperty(ref _statusLevel, value); }

    /// <summary>Personalization that affects the hub (greeting name, connector lines).</summary>
    public AppearanceState Appearance { get; }

    /// <summary>"Good evening" or, with a display name set, "Good evening, Stef".</summary>
    private void UpdateGreeting()
    {
        var greeting = DashboardViewModel.BuildGreeting(_time.GetLocalNow().Hour);
        Greeting = string.IsNullOrWhiteSpace(Appearance.DisplayName) ? greeting : $"{greeting}, {Appearance.DisplayName}";
    }

    public void OnNavigatedTo()
    {
        if (!_staticLoaded)
        {
            _staticLoaded = true;
            MachineName = _systemInfo.MachineName;
            var os = _systemInfo.GetOperatingSystem();
            try
            {
                var cpu = _systemInfo.GetProcessor();
                ProcessorName = CleanProcessorName(cpu.Name);
                ProcessorDetail = $"{cpu.LogicalProcessorCount} threads";
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException)
            {
                ProcessorName = "Processor not reported";
            }

            WindowsLabel = string.IsNullOrWhiteSpace(os.DisplayVersion)
                ? $"{os.ProductName} · build {os.BuildLabel}"
                : $"{os.ProductName} {os.DisplayVersion} · build {os.BuildLabel}";
            _ = LoadGraphicsAsync();
        }

        UpdateGreeting();
        RefreshDrives();

        _monitor.SampleTaken -= OnSampleTaken;
        _monitor.SampleTaken += OnSampleTaken;
        if (_monitor.Latest is { } latest)
        {
            ApplySample(latest);
        }
    }

    public void OnNavigatedFrom() => _monitor.SampleTaken -= OnSampleTaken;

    internal void ApplySample(PerformanceSample sample)
    {
        var culture = CultureInfo.CurrentCulture;
        if (sample.CpuUsagePercent is { } cpu)
        {
            CpuText = cpu.ToString("0", culture) + "%";
            CpuPercent = cpu;
        }
        else
        {
            CpuText = "…";
        }

        CpuHistory = _monitor.CpuHistory;

        if (sample.Memory is { } memory)
        {
            MemoryText = memory.UsagePercent.ToString("0", culture) + "%";
            MemoryPercent = memory.UsagePercent;
            MemoryDetail = $"{ByteFormatter.Format(memory.UsedBytes)} of {ByteFormatter.Format(memory.TotalBytes)}";
        }
        else
        {
            MemoryText = "n/a";
            MemoryDetail = "Not reported";
        }

        UptimeText = DurationFormatter.FormatUptime(_systemInfo.GetUptime());
        UpdateStatus(sample.Memory);
    }

    private void RefreshDrives()
    {
        _drives = _systemInfo.GetFixedDrives();
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var system = _drives.FirstOrDefault(d => string.Equals(d.RootPath, systemRoot, StringComparison.OrdinalIgnoreCase))
                     ?? _drives.FirstOrDefault();
        if (system is null)
        {
            DiskText = "n/a";
            DiskDetail = "No fixed drive could be read";
            DiskPercent = 0;
        }
        else
        {
            DiskText = ByteFormatter.Format(system.FreeBytes, 0) + " free";
            DiskPercent = system.UsagePercent;
            DiskDetail = $"{system.RootPath.TrimEnd('\\')} · {ByteFormatter.Format(system.TotalBytes, 0)} total";
        }

        UpdateStatus(_monitor.Latest?.Memory);
    }

    private void UpdateStatus(MemoryStatus? memory)
    {
        var health = HealthEvaluator.Evaluate(memory, _drives);
        StatusLevel = health.Level;
        StatusTitle = health.Level == HealthLevel.Healthy
            ? "Everything looks good"
            : health.Findings[0];
    }

    private async Task LoadGraphicsAsync()
    {
        try
        {
            var inventory = await _inventory.GetAsync();
            GraphicsText = DashboardViewModel.DescribeGraphics(inventory.Graphics);
            var cpu = inventory.Processor;
            var parts = new List<string>();
            if (cpu.PhysicalCores is { } cores)
            {
                parts.Add($"{cores} cores");
            }

            parts.Add($"{cpu.LogicalProcessors} threads");
            if (cpu.MaxClockMHz is { } mhz)
            {
                parts.Add((mhz / 1000.0).ToString("0.0#", System.Globalization.CultureInfo.CurrentCulture) + " GHz");
            }

            ProcessorName = CleanProcessorName(cpu.Name);
            ProcessorDetail = string.Join(" · ", parts);
        }
        catch (Exception)
        {
            GraphicsText = "Graphics not reported";
        }
    }

    private void OnSampleTaken(object? sender, PerformanceSample sample) => ApplySample(sample);

    /// <summary>Removes trademark clutter and repeated spaces from the name Windows reports.</summary>
    internal static string CleanProcessorName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Processor not reported";
        }

        var cleaned = name.Replace("(R)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(" CPU ", " ", StringComparison.OrdinalIgnoreCase);
        return string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
