using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Collections;
using avgstef.Core.Formatting;
using avgstef.Core.SystemInfo;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public sealed record InfoRow(string Label, string Value);

/// <summary>A titled group of rows, e.g. one graphics adapter or one disk. <see cref="BadgeSeverity"/> feeds SeverityToBrush.</summary>
public sealed record HardwareItem(string Title, string? Badge, string? BadgeSeverity, IReadOnlyList<InfoRow> Rows)
{
    public bool HasBadge => !string.IsNullOrEmpty(Badge);
}

/// <summary>
/// Hardware Monitor page: detailed, read-only inventory plus the live CPU and memory readings.
/// The inventory is collected once and cached; live sampling is shared with the rest of the app.
/// </summary>
public sealed class HardwareMonitorViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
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
                new("CPU", "—", "Icon.Cpu"),
                new("Memory", "—", "Icon.Memory"),
                new("GPU load", "—", "Icon.Gpu"),
                new("Disks", "—", "Icon.Storage"),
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

        _heroStats[0].Value = HeroStat.Show(CpuUsageText);
        _heroStats[1].Value = HeroStat.Show(MemoryUsageText);
        _heroStats[2].Value = HeroStat.Show(GpuUsageText);
        _heroStats[3].Value = HeroStat.Show(Disks.Count == 0 ? "—" : Disks.Count.ToString(CultureInfo.CurrentCulture));
    }

    private const string NotReported = "Not reported";

    private readonly InventoryService _inventory;
    private readonly LiveMonitorService _monitor;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<HardwareMonitorViewModel> _logger;

    private bool _isLoading;
    private string? _errorMessage;
    private string _collectedAtText = string.Empty;
    private IReadOnlyList<InfoRow> _processorRows = [];
    private IReadOnlyList<InfoRow> _systemRows = [];
    private IReadOnlyList<HardwareItem> _graphics = [];
    private IReadOnlyList<HardwareItem> _memoryModules = [];
    private IReadOnlyList<HardwareItem> _disks = [];
    private IReadOnlyList<string> _warnings = [];
    private string _memorySummary = string.Empty;
    private string _cpuUsageText = "Measuring…";
    private double[] _cpuHistory = [];
    private string _memoryUsageText = "Measuring…";
    private double[] _memoryHistory = [];
    private string _gpuUsageText = "Measuring…";
    private double[] _gpuHistory = [];
    private int _rangeSeconds = 60;

    public HardwareMonitorViewModel(
        InventoryService inventory,
        LiveMonitorService monitor,
        ISystemInfoProvider systemInfo,
        ILogger<HardwareMonitorViewModel> logger)
    {
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(refresh: true), () => !IsLoading);
    }

    public IAsyncRelayCommand RefreshCommand { get; }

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

    public string? ErrorMessage { get => _errorMessage; private set => SetProperty(ref _errorMessage, value); }

    public string CollectedAtText { get => _collectedAtText; private set => SetProperty(ref _collectedAtText, value); }

    public IReadOnlyList<InfoRow> ProcessorRows { get => _processorRows; private set => SetProperty(ref _processorRows, value); }

    public IReadOnlyList<InfoRow> SystemRows { get => _systemRows; private set => SetProperty(ref _systemRows, value); }

    public IReadOnlyList<HardwareItem> Graphics { get => _graphics; private set => SetProperty(ref _graphics, value); }

    public IReadOnlyList<HardwareItem> MemoryModules { get => _memoryModules; private set => SetProperty(ref _memoryModules, value); }

    public IReadOnlyList<HardwareItem> Disks { get => _disks; private set => SetProperty(ref _disks, value); }

    public IReadOnlyList<string> Warnings { get => _warnings; private set => SetProperty(ref _warnings, value); }

    public string MemorySummary { get => _memorySummary; private set => SetProperty(ref _memorySummary, value); }

    public string CpuUsageText { get => _cpuUsageText; private set => SetProperty(ref _cpuUsageText, value); }

    public double[] CpuHistory { get => _cpuHistory; private set => SetProperty(ref _cpuHistory, value); }

    public string MemoryUsageText { get => _memoryUsageText; private set => SetProperty(ref _memoryUsageText, value); }

    public double[] MemoryHistory { get => _memoryHistory; private set => SetProperty(ref _memoryHistory, value); }

    public string GpuUsageText { get => _gpuUsageText; private set => SetProperty(ref _gpuUsageText, value); }

    public double[] GpuHistory { get => _gpuHistory; private set => SetProperty(ref _gpuHistory, value); }

    public bool HasGpuReading => _gpuHistory.Length > 0;

    /// <summary>How much history the graphs show: 60, 300, 900 or 3600 seconds.</summary>
    public int RangeSeconds
    {
        get => _rangeSeconds;
        set
        {
            if (value is 60 or 300 or 900 or 3600 && SetProperty(ref _rangeSeconds, value))
            {
                OnPropertyChanged(nameof(RangeText));
                UpdateHistories();
            }
        }
    }

    public string RangeText => _rangeSeconds switch
    {
        60 => "Last minute",
        300 => "Last 5 minutes",
        900 => "Last 15 minutes",
        _ => "Last hour",
    };

    public IRelayCommand<string> SetRangeCommand => _setRangeCommand ??= new RelayCommand<string>(v =>
    {
        if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            RangeSeconds = seconds;
        }
    });

    private IRelayCommand<string>? _setRangeCommand;

    public void OnNavigatedTo()
    {
        _monitor.GpuSamplingEnabled = true;
        _monitor.SampleTaken -= OnSampleTaken;
        _monitor.SampleTaken += OnSampleTaken;
        if (_monitor.Latest is { } latest)
        {
            ApplySample(latest);
        }

        if (_inventory.Latest is { } cached)
        {
            Apply(cached);
        }
        else
        {
            _ = LoadAsync(refresh: false);
        }
    }

    public void OnNavigatedFrom()
    {
        _monitor.SampleTaken -= OnSampleTaken;
        _monitor.GpuSamplingEnabled = false;
    }

    internal async Task LoadAsync(bool refresh)
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            Apply(await _inventory.GetAsync(refresh));
        }
        catch (Exception ex)
        {
            // Inventory is informational; a failure must not take the page down, and must not be hidden either.
            _logger.LogError(ex, "Hardware inventory collection failed");
            ErrorMessage = $"Hardware details could not be read: {PlainError.Explain(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    internal void Apply(HardwareInventory inventory)
    {
        var culture = CultureInfo.CurrentCulture;
        var cpu = inventory.Processor;

        ProcessorRows =
        [
            new("Model", cpu.Name),
            new("Manufacturer", cpu.Manufacturer ?? NotReported),
            new("Cores / threads", (cpu.PhysicalCores?.ToString(culture) ?? "?") + " / " + cpu.LogicalProcessors.ToString(culture)),
            new("Maximum clock", cpu.MaxClockMHz is { } mhz ? (mhz / 1000.0).ToString("0.00", culture) + " GHz" : NotReported),
            new("L2 cache", cpu.L2CacheKB is { } l2 ? ByteFormatter.Format(l2 * 1024d) : NotReported),
            new("L3 cache", cpu.L3CacheKB is { } l3 ? ByteFormatter.Format(l3 * 1024d) : NotReported),
        ];

        Graphics = inventory.Graphics.Select(g => new HardwareItem(g.Name, null, null,
        [
            new("Dedicated memory", g.DedicatedMemoryBytes is { } vram
                ? ByteFormatter.Format(vram) + (g.DedicatedMemoryMayBeCapped ? " (reported, may be capped at 4 GB)" : string.Empty)
                : NotReported),
            new("Driver version", g.DriverVersion ?? NotReported),
            new("Driver date", g.DriverDate?.ToString("d", culture) ?? NotReported),
            new("Current mode", g.CurrentMode ?? "Inactive"),
        ])).ToList();

        var installed = inventory.MemoryModules.Aggregate(0UL, (sum, m) => sum + m.CapacityBytes);
        MemorySummary = inventory.MemoryModules.Count == 0
            ? "Memory modules were not reported."
            : $"{inventory.MemoryModules.Count} module{(inventory.MemoryModules.Count == 1 ? string.Empty : "s")} · {ByteFormatter.Format(installed)} installed";
        MemoryModules = inventory.MemoryModules.Select(m => new HardwareItem(m.Slot, ByteFormatter.Format(m.CapacityBytes, 0), null,
        [
            new("Speed", m.SpeedMTs is { } speed ? speed.ToString(culture) + " MT/s" : NotReported),
            new("Manufacturer", m.Manufacturer ?? NotReported),
            new("Part number", m.PartNumber ?? NotReported),
        ])).ToList();

        Disks = inventory.Disks.Select(d => new HardwareItem(d.Model, d.Health == DiskHealth.Unknown ? "Health unknown" : d.Health.ToString(), DiskSeverity(d.Health),
            DiskRows(d, culture))).ToList();

        var system = inventory.System;
        SystemRows =
        [
            new("Manufacturer", system.Manufacturer ?? NotReported),
            new("Model", system.Model ?? NotReported),
            new("BIOS / firmware version", system.BiosVersion ?? NotReported),
            new("Windows installed", system.InstallDate?.ToString("d", culture) ?? NotReported),
            new("Last boot", system.LastBoot?.ToString("g", culture) ?? NotReported),
            new("Uptime", DurationFormatter.FormatUptime(_systemInfo.GetUptime())),
        ];

        Warnings = inventory.Warnings;
        CollectedAtText = "Collected " + inventory.CollectedAt.ToString("T", culture);
    }

    internal static IReadOnlyList<InfoRow> DiskRows(PhysicalDiskInfo disk, CultureInfo culture)
    {
        var rows = new List<InfoRow>
        {
            new("Type", StorageCodes.Describe(disk.MediaType)),
            new("Interface", disk.BusType),
            new("Capacity", disk.SizeBytes > 0 ? ByteFormatter.Format(disk.SizeBytes) : NotReported),
        };

        if (disk.Reliability is { HasAny: true } r)
        {
            if (r.TemperatureCelsius is { } temperature)
            {
                rows.Add(new("Temperature", temperature.ToString(culture) + " °C"));
            }

            if (r.WearPercent is { } wear)
            {
                rows.Add(new("Wear", wear.ToString(culture) + "% of rated life used"));
            }

            if (r.PowerOnHours is { } hours)
            {
                rows.Add(new("Powered on", hours.ToString("N0", culture) + " hours"));
            }

            if (r.ReadErrors is { } errors)
            {
                rows.Add(new("Read errors", errors.ToString("N0", culture)));
            }
        }
        else
        {
            rows.Add(new("Drive counters", "Not shared by this drive (often needs administrator rights)"));
        }

        return rows;
    }

    internal static string DiskSeverity(DiskHealth health) => health switch
    {
        DiskHealth.Healthy => "Healthy",
        DiskHealth.Warning => "Warning",
        DiskHealth.Unhealthy => "Error",
        _ => "Info",
    };

    private void OnSampleTaken(object? sender, PerformanceSample sample) => ApplySample(sample);

    private void ApplySample(PerformanceSample sample)
    {
        var culture = CultureInfo.CurrentCulture;
        CpuUsageText = sample.CpuUsagePercent is { } cpu ? cpu.ToString("0", culture) + "%" : "Measuring…";

        MemoryUsageText = sample.Memory is { } memory
            ? $"{memory.UsagePercent.ToString("0", culture)}% · {ByteFormatter.Format(memory.UsedBytes)} of {ByteFormatter.Format(memory.TotalBytes)}"
            : "Unavailable";
        GpuUsageText = _monitor.LatestGpu is { } gpu
            ? gpu.ToString("0", culture) + "%"
            : _monitor.GpuReported == false ? "Not reported" : "Measuring…";
        UpdateHistories();
    }

    private void UpdateHistories()
    {
        // Long series hold one value per sample; pick the samples that fit the selected range, then thin them out.
        var interval = Math.Max(1, _monitor.Interval.TotalSeconds);
        var count = (int)Math.Ceiling(_rangeSeconds / interval);
        CpuHistory = SeriesMath.Downsample(SeriesMath.TakeLast(_monitor.CpuLongHistory, count), 120);
        MemoryHistory = SeriesMath.Downsample(SeriesMath.TakeLast(_monitor.MemoryLongHistory, count), 120);
        GpuHistory = SeriesMath.Downsample(SeriesMath.TakeLast(_monitor.GpuLongHistory, count), 120);
        OnPropertyChanged(nameof(HasGpuReading));
    }
}
