using System.IO;
using System.Windows.Threading;
using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>Reminds the user to look at Maintenance every N days. It only reminds; it never cleans on its own.</summary>
public sealed class MaintenanceReminderService : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ILogger<MaintenanceReminderService> _logger;
    private DispatcherTimer? _timer;
    private bool _remindedThisSession;

    private readonly avgstef.Core.Gaming.IGameSessionState? _gameSession;

    public MaintenanceReminderService(ISettingsService settings, INotificationService notifications, TimeProvider time, ILogger<MaintenanceReminderService> logger,
        avgstef.Core.Gaming.IGameSessionState? gameSession = null)
    {
        _gameSession = gameSession;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void Start()
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(2) };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(6);
            try
            {
                await CheckAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogError(ex, "Cleanup reminder check failed");
            }
        };
        _timer.Start();
    }

    public void Dispose()
    {
        _timer?.Stop();
        _timer = null;
    }

    internal async Task CheckAsync()
    {
        var settings = _settings.Current;
        if (settings.CleanupReminderDays <= 0 || _remindedThisSession || _gameSession?.HoldBackgroundWork == true)
        {
            return;
        }

        var now = _time.GetUtcNow();
        if (settings.LastCleanup is null)
        {
            // First run: start counting from today instead of nagging straight away.
            var copy = settings.Clone();
            copy.LastCleanup = now;
            try
            {
                await _settings.SaveAsync(copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Could not store the cleanup baseline");
            }

            return;
        }

        var days = (now - settings.LastCleanup.Value).TotalDays;
        if (days >= settings.CleanupReminderDays)
        {
            _remindedThisSession = true;
            _notifications.Post(NotificationSeverity.Info, "Time for a tidy-up",
                $"It has been {(int)days} days since your last cleanup. Maintenance shows what can be freed before anything is removed.");
        }
    }
}
