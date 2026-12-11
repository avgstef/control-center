namespace avgstef.Core.Notifications;

public enum NotificationSeverity
{
    Info,
    Success,
    Warning,
    Error,
}

public sealed record AppNotification(Guid Id, DateTimeOffset Timestamp, NotificationSeverity Severity, string Title, string Message);

/// <summary>Posts messages to the in-app notification center.</summary>
public interface INotificationService
{
    /// <summary>Raised when a notification is posted. May be raised on any thread.</summary>
    event EventHandler<AppNotification>? NotificationPosted;

    void Post(NotificationSeverity severity, string title, string message);
}
