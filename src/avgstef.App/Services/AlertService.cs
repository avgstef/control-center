using System.IO;
using System.Globalization;
using avgstef.Core.Configuration;
using avgstef.Core.Monitoring;
using avgstef.Core.Notifications;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Watches live readings and warns when the processor or memory stays busy for a minute, or a drive is nearly full.
/// Each alert has a 30-minute cooldown so it informs without nagging. Nothing is changed automatically.
/// </summary>
public sealed class AlertService : IDisposable
{
    private static readonly TimeSpan Sustain = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan DiskCheckEvery = TimeSpan.FromMinutes(10);

    private readonly LiveMonitorService _monitor;
    private readonly ISettingsService _settings;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ILogger<AlertService> _logger;
    private readonly SustainedThreshold _cpu = new(Sustain, Cooldown);
    private readonly SustainedThreshold _memory = new(Sustain, Cooldown);
    private readonly Dictionary<string, DateTimeOffset> _diskAlerts = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastDiskCheck = DateTimeOffset.MinValue;
    private bool _started;

    public AlertService(
        LiveMonitorService monitor,
        ISettingsService settings,
        ISystemInfoProvider systemInfo,
        INotificationService notifications,
        TimeProvider time,
        ILogger<AlertService> logger)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void Start()
    {
        if (!_started)
        {
            _started = true;
            _monitor.SampleTaken += OnSample;
        }
    }

    public void Dispose()
    {
        if (_started)
        {
            _monitor.SampleTaken -= OnSample;
            _started = false;
        }
    }

    private void OnSample(object? sender, PerformanceSample sample) => Evaluate(sample);

    internal void Evaluate(PerformanceSample sample)
    {
        var settings = _settings.Current;
        if (!settings.AlertsEnabled)
        {
            _cpu.Reset();
            _memory.Reset();
            return;
        }

        var now = _time.GetUtcNow();
        var culture = CultureInfo.CurrentCulture;
        if (sample.CpuUsagePercent is { } cpu && _cpu.Observe(cpu, settings.CpuAlertPercent, now))
        {
            _notifications.Post(NotificationSeverity.Warning, "Processor has been busy",
                $"CPU use has stayed above {settings.CpuAlertPercent.ToString(culture)}% for a minute. Task Manager shows which app is responsible.");
        }

        if (sample.Memory is { } memory && _memory.Observe(memory.UsagePercent, settings.MemoryAlertPercent, now))
        {
            _notifications.Post(NotificationSeverity.Warning, "Memory is nearly full",
                $"Memory use has stayed above {settings.MemoryAlertPercent.ToString(culture)}% for a minute. Closing unused apps or browser tabs frees it.");
        }

        if (now - _lastDiskCheck >= DiskCheckEvery)
        {
            _lastDiskCheck = now;
            CheckDisks(settings, now);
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
                $"Only {freePercent.ToString("0", CultureInfo.CurrentCulture)}% is free. Maintenance can show what is taking up space.");
        }
    }
}
