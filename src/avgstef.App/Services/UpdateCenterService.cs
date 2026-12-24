using avgstef.Core.Formatting;
using System.IO;
using System.Windows.Threading;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using avgstef.Core.Software;
using avgstef.Core.Updates;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Shared update state for the Update Center and the scheduler: which apps have updates (WinGet), what Windows Update
/// offers, and when avgstef last looked. Scheduled checks run while avgstef is open; software updates are installed
/// automatically only when the user chose that, inside their maintenance window, on mains power, and never for pinned apps.
/// Windows updates are only ever listed; installing them is left to Windows Update.
/// </summary>
public sealed class UpdateCenterService : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(15);

    private readonly IWinGetClient _winget;
    private readonly IWindowsUpdateClient _windowsUpdate;
    private readonly ISettingsService _settings;
    private readonly SoftwareQueueService _queue;
    private readonly LiveMonitorService _monitor;
    private readonly INotificationService _notifications;
    private readonly IActivityLog _activity;
    private readonly TimeProvider _time;
    private readonly ILogger<UpdateCenterService> _logger;
    private readonly SemaphoreSlim _checkGate = new(1, 1);
    private DispatcherTimer? _timer;
    private readonly avgstef.Core.Gaming.IGameSessionState? _gameSession;
    private int _failures;
    private DateTimeOffset _notBefore;

    public UpdateCenterService(
        IWinGetClient winget,
        IWindowsUpdateClient windowsUpdate,
        ISettingsService settings,
        SoftwareQueueService queue,
        LiveMonitorService monitor,
        INotificationService notifications,
        IActivityLog activity,
        TimeProvider time,
        ILogger<UpdateCenterService> logger,
        avgstef.Core.Gaming.IGameSessionState? gameSession = null)
    {
        _gameSession = gameSession;
        _winget = winget ?? throw new ArgumentNullException(nameof(winget));
        _windowsUpdate = windowsUpdate ?? throw new ArgumentNullException(nameof(windowsUpdate));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Raised after a check finishes or the pinned list changes. Raised on the caller's thread.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<WinGetPackage> SoftwareUpdates { get; private set; } = [];

    public bool? IsWinGetAvailable { get; private set; }

    public string? SoftwareError { get; private set; }

    public WindowsUpdateScan? WindowsScan { get; private set; }

    public string? WindowsError { get; private set; }

    public bool IsCheckingSoftware { get; private set; }

    public bool IsCheckingWindows { get; private set; }

    public DateTimeOffset? LastChecked => _settings.Current.LastUpdateCheck;

    public IReadOnlyList<string> Pinned => _settings.Current.PinnedPackageIds;

    public bool IsPinned(string packageId) => UpdateSchedule.IsPinned(Pinned, packageId);

    public IReadOnlyList<WinGetPackage> UnpinnedUpdates => SoftwareUpdates.Where(p => !IsPinned(p.Id)).ToList();

    /// <summary>Starts the 15-minute schedule check on the UI dispatcher.</summary>
    public void Start()
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _timer.Tick += async (_, _) => await SafeTickAsync();
        _timer.Start();

        // First look a minute after start-up so it never slows the launch.
        var first = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        first.Tick += async (_, _) =>
        {
            first.Stop();
            await SafeTickAsync();
        };
        first.Start();
    }

    public void Dispose()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>Timer callbacks must never throw: a failed background check is logged and retried on the next tick.</summary>
    private async Task SafeTickAsync()
    {
        try
        {
            await TickAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogError(ex, "Scheduled update check failed");
        }
    }

    /// <summary>One scheduler step: check when due, notify, and install in the maintenance window if allowed.</summary>
    internal async Task TickAsync()
    {
        // Game Boost: no checks, downloads or installs while a game is running.
        if (_gameSession?.HoldBackgroundWork == true)
        {
            return;
        }

        var settings = _settings.Current;
        var now = _time.GetLocalNow();
        if (now >= _notBefore && UpdateSchedule.IsDue(settings.LastUpdateCheck, settings.UpdateCheckIntervalHours, now))
        {
            var before = SoftwareUpdates.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            await CheckSoftwareAsync();
            if (settings.IncludeWindowsUpdateInChecks)
            {
                await CheckWindowsAsync();
            }

            var fresh = SoftwareUpdates.Count(p => !before.Contains(p.Id));
            if (fresh > 0)
            {
                _notifications.Post(NotificationSeverity.Info, "App updates available",
                    $"{Amount.Of(SoftwareUpdates.Count, "app update")} {Amount.Is(SoftwareUpdates.Count)} ready in Care › Apps › Updates.");
            }

            if (WindowsScan is { Updates.Count: > 0 } scan && settings.IncludeWindowsUpdateInChecks)
            {
                _notifications.Post(NotificationSeverity.Info, "Windows updates available",
                    $"Windows Update has {Amount.Of(scan.Updates.Count, "update")}. Install them from Windows Update.");
            }
        }

        await AutoInstallIfAllowedAsync(now);
    }

    internal async Task AutoInstallIfAllowedAsync(DateTimeOffset now)
    {
        var settings = _settings.Current;
        var today = DateOnly.FromDateTime(now.DateTime);
        if (settings.SoftwareUpdateMode != SoftwareUpdateMode.InstallInWindow
            || !UpdateSchedule.IsInWindow(settings.MaintenanceWindowStartHour, settings.MaintenanceWindowEndHour, now.Hour)
            || settings.LastAutomaticUpdate == today
            || _queue.IsBusy)
        {
            return;
        }

        if (_monitor.Latest?.Battery is { IsOnAcPower: false })
        {
            _logger.LogInformation("Skipping automatic updates: running on battery");
            return;
        }

        var toInstall = UnpinnedUpdates.Where(p => p.IsFromRepository).ToList();
        if (toInstall.Count == 0)
        {
            return;
        }

        _activity.Record(ActivitySeverity.Info, $"Maintenance window: updating {Amount.Of(toInstall.Count, "app")}");
        _notifications.Post(NotificationSeverity.Info, "Installing app updates",
            $"Your maintenance window started, so avgstef is updating {Amount.Of(toInstall.Count, "app")}. Pinned apps are skipped.");

        foreach (var package in toInstall)
        {
            if (_gameSession?.HoldBackgroundWork == true)
            {
                // A game started in the middle. The rest follows later in the same window, or tomorrow.
                _logger.LogInformation("Automatic updates wait for the game to end");
                return;
            }

            _queue.Enqueue(SoftwareOperationKind.Upgrade, package);
            await _queue.WhenIdle;
        }

        await SaveAsync(s => s.LastAutomaticUpdate = today);
        await CheckSoftwareAsync();
    }

    public async Task CheckSoftwareAsync(CancellationToken cancellationToken = default)
    {
        await _checkGate.WaitAsync(cancellationToken);
        IsCheckingSoftware = true;
        RaiseChanged();
        try
        {
            IsWinGetAvailable = await _winget.GetVersionAsync(cancellationToken) is not null;
            if (IsWinGetAvailable == true)
            {
                SoftwareUpdates = await _winget.ListUpgradesAsync(cancellationToken);
                SoftwareError = null;
            }
            else
            {
                SoftwareUpdates = [];
                SoftwareError = "WinGet (App Installer) is not installed, so app updates cannot be checked.";
            }

            _failures = 0;
            _notBefore = default;
            await SaveAsync(s => s.LastUpdateCheck = _time.GetUtcNow());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is WinGetException or InvalidOperationException or IOException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            // Without internet the next try would fail as well, so the pause doubles: 30 minutes, 1 hour, up to 8 hours.
            _failures++;
            _notBefore = _time.GetLocalNow() + TimeSpan.FromMinutes(15 * Math.Pow(2, Math.Min(_failures, 5)));
            _logger.LogWarning(ex, "Checking for app updates failed");
            SoftwareError = "App updates could not be checked: " + PlainError.Explain(ex);
        }
        finally
        {
            IsCheckingSoftware = false;
            _checkGate.Release();
            RaiseChanged();
        }
    }

    public async Task CheckWindowsAsync(CancellationToken cancellationToken = default)
    {
        if (IsCheckingWindows)
        {
            return;
        }

        IsCheckingWindows = true;
        RaiseChanged();
        try
        {
            WindowsScan = await _windowsUpdate.SearchAsync(cancellationToken);
            WindowsError = null;
        }
        catch (TimeoutException)
        {
            WindowsError = "Windows Update took too long to answer. It may be busy installing updates; try again later.";
        }
        catch (InvalidOperationException ex)
        {
            WindowsError = PlainError.Explain(ex);
        }
        finally
        {
            IsCheckingWindows = false;
            RaiseChanged();
        }
    }

    public async Task SetPinnedAsync(string packageId, bool pinned)
    {
        await SaveAsync(s =>
        {
            s.PinnedPackageIds.RemoveAll(p => string.Equals(p, packageId, StringComparison.OrdinalIgnoreCase));
            if (pinned)
            {
                s.PinnedPackageIds.Add(packageId);
            }
        });
        RaiseChanged();
    }

    public async Task SaveScheduleAsync(int intervalHours, bool includeWindows, SoftwareUpdateMode mode, int startHour, int endHour)
    {
        await SaveAsync(s =>
        {
            s.UpdateCheckIntervalHours = intervalHours;
            s.IncludeWindowsUpdateInChecks = includeWindows;
            s.SoftwareUpdateMode = mode;
            s.MaintenanceWindowStartHour = startHour;
            s.MaintenanceWindowEndHour = endHour;
        });
        RaiseChanged();
    }

    private async Task SaveAsync(Action<AppSettings> change)
    {
        try
        {
            await _settings.UpdateAsync(change);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Saving update settings failed");
            _notifications.Post(NotificationSeverity.Error, "Update settings were not saved", PlainError.Explain(ex));
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
