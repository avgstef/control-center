using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Notifications;

/// <summary>
/// Routes notifications to the notification center. Informational messages respect the user's preference;
/// warnings and errors are always delivered.
/// </summary>
public sealed class NotificationService : INotificationService
{
    private readonly ISettingsService _settings;
    private readonly ILogger<NotificationService> _logger;
    private readonly TimeProvider _time;

    public NotificationService(ISettingsService settings, ILogger<NotificationService> logger, TimeProvider time)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public event EventHandler<AppNotification>? NotificationPosted;

    public void Post(NotificationSeverity severity, string title, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        message ??= string.Empty;

        var isInformational = severity is NotificationSeverity.Info or NotificationSeverity.Success;
        if (isInformational && !_settings.Current.ShowInformationalNotifications)
        {
            _logger.LogDebug("Informational notification suppressed by preference: {NotificationTitle}", title);
            return;
        }

        var notification = new AppNotification(Guid.NewGuid(), _time.GetLocalNow(), severity, title, message);
        var level = isInformational ? LogLevel.Information : LogLevel.Warning;
        _logger.Log(level, "Notification [{NotificationSeverity}] {NotificationTitle}: {NotificationMessage}", severity, title, message);
        NotificationPosted?.Invoke(this, notification);
    }
}
