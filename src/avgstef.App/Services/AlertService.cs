using System.Globalization;
using System.IO;
using System.Windows.Threading;
using avgstef.Core.Configuration;
using avgstef.Core.Gaming;
using avgstef.Core.Monitoring;
using avgstef.Core.Notifications;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Warns when the processor or memory stays busy, the graphics card stays hot or a drive is nearly full, and names the program
/// behind it. It is silent while a game runs, because a busy PC is normal then. Nothing is changed automatically.
/// </summary>
public sealed class AlertService : IDisposable
{
    private static readonly TimeSpan Sustain = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DiskCheckEvery = TimeSpan.FromMinutes(10);

    /// <summary>How often it looks while the window is minimized and nothing else reads the PC.</summary>
    private static readonly TimeSpan Background = TimeSpan.FromSeconds(20);

    private readonly LiveMonitorService _monitor;
    private readonly ISettingsService _settings;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ILogger<AlertService> _logger;
    private readonly IGameSessionState? _games;
    private readonly IProcessLoad? _load;
    private readonly IGpuTemperatureSource? _temperature;
    private readonly SustainedThreshold _cpu = new(Sustain, Cooldown);
    private readonly SustainedThreshold _memory = new(Sustain, Cooldown);
    private readonly SustainedThreshold _heat = new(Sustain, Cooldown);
    private readonly Dictionary<string, DateTimeOffset> _diskAlerts = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastDiskCheck = DateTimeOffset.MinValue;
    private DispatcherTimer? _timer;
    private bool _working;
    private bool _started;

    public AlertService(
        LiveMonitorService monitor,
        ISettingsService settings,
        ISystemInfoProvider systemInfo,
        INotificationService notifications,
        TimeProvider time,
        ILogger<AlertService> logger,
        IGameSessionState? games = null,
        IProcessLoad? load = null,
        IGpuTemperatureSource? temperature = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _games = games;
        _load = load;
        _temperature = temperature;
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _monitor.SampleTaken += OnSample;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Background };
        _timer.Tick += (_, _) =>
        {
            if (!_monitor.IsRunning && _settings.Current.AlertsEnabled && _games?.IsGameRunning != true)
            {
                _ = _monitor.SampleNowAsync();
            }
        };
        _timer.Start();
    }

    public void Dispose()
    {
        if (_started)
        {
            _timer?.Stop();
            _monitor.SampleTaken -= OnSample;
            _started = false;
        }
    }

    private async void OnSample(object? sender, PerformanceSample sample)
    {
        // Naming the program behind the load takes a second, so readings can arrive meanwhile.
        if (_working)
        {
            return;
        }

        _working = true;
        try
        {
            await EvaluateAsync(sample);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "An alert could not be checked");
        }
        finally
        {
            _working = false;
        }
    }

    internal async Task EvaluateAsync(PerformanceSample sample)
    {
        var settings = _settings.Current;
        if (!settings.AlertsEnabled || _games?.IsGameRunning == true)
        {
            _cpu.Interrupt();
            _memory.Interrupt();
            _heat.Interrupt();
            return;
        }

        var now = _time.GetUtcNow();
        var culture = CultureInfo.CurrentCulture;
        if (sample.CpuUsagePercent is { } cpu && _cpu.Observe(cpu, settings.CpuAlertPercent, now))
        {
            var cause = await CauseAsync(memory: false);
            _notifications.Post(NotificationSeverity.Warning, "Processor has been busy",
                $"CPU use has stayed above {settings.CpuAlertPercent.ToString(culture)}% for a minute. {cause ?? "Task Manager shows which app is responsible."}");
        }

        if (sample.Memory is { } memory && _memory.Observe(memory.UsagePercent, settings.MemoryAlertPercent, now))
        {
            var cause = await CauseAsync(memory: true);
            _notifications.Post(NotificationSeverity.Warning, "Memory is nearly full",
                $"Memory use has stayed above {settings.MemoryAlertPercent.ToString(culture)}% for a minute. {cause ?? "Closing unused apps or browser tabs frees it."}");
        }

        if (settings.HeatAlertCelsius > 0 && _temperature is not null && await Task.Run(_temperature.Sample) is { } heat && _heat.Observe(heat, settings.HeatAlertCelsius, now))
        {
            _notifications.Post(NotificationSeverity.Warning, "The graphics card is hot without a game",
                $"It has been at {settings.HeatAlertCelsius.ToString(culture)} °C or more for a minute, now {heat.ToString("0", culture)} °C. Check that its fans turn and that air can get in; Performance shows its fans.");
        }

        if (now - _lastDiskCheck >= DiskCheckEvery)
        {
            _lastDiskCheck = now;
            CheckDisks(settings, now);
        }
    }

    private async Task<string?> CauseAsync(bool memory)
    {
        if (_load is null)
        {
            return null;
        }

        try
        {
            return (memory ? await _load.LargestAsync() : await _load.BusiestAsync()) is { } share ? ProcessLoad.Describe(share, memory) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "The program behind the load could not be found");
            return null;
        }
    }

    private void CheckDisks(AppSettings settings, DateTimeOffset now)
    {
        IReadOnlyList<DriveSnapshot> drives;
        try
        {
            drives = _systemInfo.GetFixedDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not read drives for the low-space alert");
            return;
        }

        foreach (var drive in drives.Where(d => d.TotalBytes > 0))
        {
            var freePercent = drive.FreePercent;
            if (freePercent >= settings.LowDiskAlertPercent)
            {
                continue;
            }

            if (_diskAlerts.TryGetValue(drive.RootPath, out var last) && now - last < TimeSpan.FromHours(6))
            {
                continue;
            }

            _diskAlerts[drive.RootPath] = now;
            _notifications.Post(NotificationSeverity.Warning, $"Drive {drive.RootPath} is almost full",
                $"Only {freePercent.ToString("0", CultureInfo.CurrentCulture)}% is free. Care, Clean up shows what is taking up space.");
        }
    }
}
