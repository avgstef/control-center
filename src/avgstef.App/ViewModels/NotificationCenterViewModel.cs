using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Notifications;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>Backs the bell icon and notification flyout in the top bar.</summary>
public sealed class NotificationCenterViewModel : ObservableObject
{
    public const int MaxItems = 50;

    private int _unreadCount;
    private bool _isOpen;

    public NotificationCenterViewModel(INotificationService notifications, IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(dispatcher);

        ClearAllCommand = new RelayCommand(ClearAll, () => Items.Count > 0);
        notifications.NotificationPosted += (_, notification) => dispatcher.Post(() => Add(notification));
    }

    public ObservableCollection<NotificationItemViewModel> Items { get; } = new();

    public IRelayCommand ClearAllCommand { get; }

    public int UnreadCount
    {
        get => _unreadCount;
        private set
        {
            if (SetProperty(ref _unreadCount, value))
            {
                OnPropertyChanged(nameof(HasUnread));
                OnPropertyChanged(nameof(UnreadBadge));
            }
        }
    }

    public bool HasUnread => UnreadCount > 0;

    public string UnreadBadge => UnreadCount > 9 ? "9+" : UnreadCount.ToString(CultureInfo.CurrentCulture);

    /// <summary>The newest notification, for screen readers.</summary>
    public string? LatestText { get; private set; }

    public bool HasItems => Items.Count > 0;

    /// <summary>Opening the flyout marks everything as read.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (SetProperty(ref _isOpen, value) && value)
            {
                UnreadCount = 0;
            }
        }
    }

    internal void Add(AppNotification notification)
    {
        Items.Insert(0, new NotificationItemViewModel(notification, Dismiss));
        LatestText = $"{notification.Title}. {notification.Message}";
        OnPropertyChanged(nameof(LatestText));
        while (Items.Count > MaxItems)
        {
            Items.RemoveAt(Items.Count - 1);
        }

        if (!IsOpen)
        {
            UnreadCount = Math.Min(UnreadCount + 1, MaxItems);
        }

        OnItemsChanged();
    }

    private void Dismiss(NotificationItemViewModel item)
    {
        Items.Remove(item);
        OnItemsChanged();
    }

    private void ClearAll()
    {
        Items.Clear();
        UnreadCount = 0;
        OnItemsChanged();
    }

    private void OnItemsChanged()
    {
        OnPropertyChanged(nameof(HasItems));
        ClearAllCommand.NotifyCanExecuteChanged();
    }
}

public sealed class NotificationItemViewModel
{
    public NotificationItemViewModel(AppNotification notification, Action<NotificationItemViewModel> dismiss)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(dismiss);
        Notification = notification;
        DismissCommand = new RelayCommand(() => dismiss(this));
    }

    public AppNotification Notification { get; }

    public string Title => Notification.Title;

    public string Message => Notification.Message;

    public NotificationSeverity Severity => Notification.Severity;

    public string TimeText => Notification.Timestamp.ToString("t", CultureInfo.CurrentCulture);

    public string IconKey => Severity switch
    {
        NotificationSeverity.Success => "Icon.Check",
        NotificationSeverity.Warning => "Icon.Warning",
        NotificationSeverity.Error => "Icon.Warning",
        _ => "Icon.Info",
    };

    public IRelayCommand DismissCommand { get; }
}
