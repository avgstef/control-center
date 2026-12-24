using System.Collections.ObjectModel;
using System.Data.Common;
using System.IO;
using System.Text;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Notifications;
using avgstef.Core.Software;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

public enum QueueStatus
{
    Pending,
    Running,
    Succeeded,
    Unverified,
    Failed,
    Cancelled,
}

/// <summary>One install, uninstall or update in the queue, with live progress.</summary>
public sealed class QueueItemViewModel : ObservableObject
{
    private const int MaxOutputLength = 20_000;

    private readonly StringBuilder _output = new();
    private QueueStatus _status = QueueStatus.Pending;
    private string _progressText = "Waiting in queue";
    private string _resultMessage = string.Empty;

    public QueueItemViewModel(SoftwareOperationKind kind, WinGetPackage package, Action<QueueItemViewModel> cancel)
    {
        Kind = kind;
        Package = package ?? throw new ArgumentNullException(nameof(package));
        ArgumentNullException.ThrowIfNull(cancel);
        CancelCommand = new RelayCommand(() => cancel(this), () => !IsFinished);
    }

    public SoftwareOperationKind Kind { get; }

    public WinGetPackage Package { get; }

    public CancellationTokenSource Cancellation { get; } = new();

    public IRelayCommand CancelCommand { get; }

    public string Title => $"{KindVerb} {Package.Name}";

    public string KindVerb => Kind switch
    {
        SoftwareOperationKind.Install => "Install",
        SoftwareOperationKind.Uninstall => "Uninstall",
        _ => "Update",
    };

    public QueueStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsRunning));
                OnPropertyChanged(nameof(IsFinished));
                OnPropertyChanged(nameof(StatusText));
                CancelCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsRunning => Status == QueueStatus.Running;

    public bool IsFinished => Status is QueueStatus.Succeeded or QueueStatus.Unverified or QueueStatus.Failed or QueueStatus.Cancelled;

    public string StatusText => Status switch
    {
        QueueStatus.Pending => "Queued",
        QueueStatus.Running => "Running",
        QueueStatus.Succeeded => "Done",
        QueueStatus.Unverified => "Not verified",
        QueueStatus.Failed => "Failed",
        _ => "Cancelled",
    };

    /// <summary>Severity name for SeverityToBrush.</summary>
    public string Severity => Status switch
    {
        QueueStatus.Succeeded => "Success",
        QueueStatus.Unverified => "Warning",
        QueueStatus.Failed => "Error",
        QueueStatus.Cancelled => "Warning",
        _ => "Info",
    };

    public string ProgressText { get => _progressText; set => SetProperty(ref _progressText, value); }

    public string ResultMessage
    {
        get => _resultMessage;
        set => SetProperty(ref _resultMessage, value);
    }

    public string Output
    {
        get
        {
            lock (_output)
            {
                return _output.ToString();
            }
        }
    }

    internal void ReportOutput(string line)
    {
        ProgressText = line;
        lock (_output)
        {
            if (_output.Length < MaxOutputLength)
            {
                _output.AppendLine(line);
            }
        }
    }

    internal void Finish(OperationOutcome outcome, string message)
    {
        Status = outcome switch
        {
            OperationOutcome.Succeeded => QueueStatus.Succeeded,
            OperationOutcome.Unverified => QueueStatus.Unverified,
            OperationOutcome.Cancelled => QueueStatus.Cancelled,
            _ => QueueStatus.Failed,
        };
        ResultMessage = message;
        ProgressText = message;
        OnPropertyChanged(nameof(Severity));
        OnPropertyChanged(nameof(Output));
    }
}

/// <summary>
/// Runs software operations one at a time. Each result is checked independently after WinGet finishes,
/// then recorded in the history database, the activity log and the notification center.
/// </summary>
public sealed class SoftwareQueueService
{
    private readonly IWinGetClient _winget;
    private readonly IOperationHistoryStore _history;
    private readonly IActivityLog _activity;
    private readonly INotificationService _notifications;
    private readonly ILogger<SoftwareQueueService> _logger;
    private readonly TimeProvider _time;
    private Task? _worker;

    public SoftwareQueueService(
        IWinGetClient winget,
        IOperationHistoryStore history,
        IActivityLog activity,
        INotificationService notifications,
        ILogger<SoftwareQueueService> logger,
        TimeProvider time)
    {
        _winget = winget ?? throw new ArgumentNullException(nameof(winget));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Raised on the calling (UI) thread after each operation finishes and is recorded.</summary>
    public event EventHandler<SoftwareOperationRecord>? OperationCompleted;

    public ObservableCollection<QueueItemViewModel> Items { get; } = new();

    public bool IsBusy => _worker is { IsCompleted: false };

    /// <summary>Completes when the queue is empty. Mainly for tests.</summary>
    public Task WhenIdle => _worker ?? Task.CompletedTask;

    public QueueItemViewModel Enqueue(SoftwareOperationKind kind, WinGetPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var existing = Items.FirstOrDefault(i => !i.IsFinished && i.Kind == kind
                                                 && string.Equals(i.Package.Id, package.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var item = new QueueItemViewModel(kind, package, Cancel);
        Items.Insert(0, item);
        if (!IsBusy)
        {
            _worker = ProcessQueueAsync();
        }

        return item;
    }

    public void Cancel(QueueItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Status == QueueStatus.Pending)
        {
            item.Finish(OperationOutcome.Cancelled, "Removed from the queue before it started.");
        }
        else if (item.IsRunning)
        {
            item.ProgressText = "Cancelling…";
            item.Cancellation.Cancel();
        }
    }

    public void ClearFinished()
    {
        foreach (var finished in Items.Where(i => i.IsFinished).ToList())
        {
            Items.Remove(finished);
            finished.Cancellation.Dispose();
        }
    }

    private async Task ProcessQueueAsync()
    {
        while (Items.LastOrDefault(i => i.Status == QueueStatus.Pending) is { } next)
        {
            try
            {
                await RunAsync(next);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Whatever went wrong, the entry has to end; a running one would block its app until the next start.
                _logger.LogError(ex, "The queue entry {PackageId} ended unexpectedly", next.Package.Id);
                if (!next.IsFinished)
                {
                    next.Finish(OperationOutcome.Failed, PlainError.Explain(ex));
                }
            }
        }
    }

    private async Task RunAsync(QueueItemViewModel item)
    {
        item.Status = QueueStatus.Running;
        item.ProgressText = "Starting WinGet…";
        var progress = new Progress<string>(item.ReportOutput);
        int? exitCode = null;
        OperationOutcome outcome;
        string message;

        try
        {
            var result = await _winget.RunOperationAsync(item.Kind, item.Package, progress, item.Cancellation.Token);
            exitCode = result.ExitCode;
            item.ProgressText = "Checking the result…";
            var targetReached = await VerifyAsync(item, result.ExitCode);
            (outcome, message) = OperationVerifier.Decide(item.Kind, result.ExitCode, targetReached);
        }
        catch (OperationCanceledException)
        {
            outcome = OperationOutcome.Cancelled;
            message = "Cancelled. If the installer had already started, it may still finish or roll back on its own.";
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            _logger.LogError(ex, "{Operation} of {PackageId} failed", item.Kind, item.Package.Id);
            outcome = OperationOutcome.Failed;
            message = PlainError.Explain(ex);
        }

        item.Finish(outcome, message);
        var record = new SoftwareOperationRecord(0, _time.GetLocalNow(), item.Kind, item.Package.Id, item.Package.Name,
            item.Kind == SoftwareOperationKind.Upgrade ? item.Package.AvailableVersion : item.Package.Version,
            outcome, exitCode, message);

        await RecordAsync(item, record);
    }

    private async Task<bool?> VerifyAsync(QueueItemViewModel item, int exitCode)
    {
        if (exitCode != 0 && exitCode != WinGetErrors.PackageAlreadyInstalled && exitCode != WinGetErrors.UpdateNotApplicable)
        {
            return null;
        }

        try
        {
            switch (item.Kind)
            {
                case SoftwareOperationKind.Install:
                    return await _winget.IsInstalledAsync(item.Package.Id);
                case SoftwareOperationKind.Uninstall:
                    return await _winget.IsInstalledAsync(item.Package.Id) is { } installed ? !installed : null;
                default:
                    var updates = await _winget.ListUpgradesAsync();
                    return !updates.Any(u => string.Equals(u.Id, item.Package.Id, StringComparison.OrdinalIgnoreCase));
            }
        }
        catch (Exception ex) when (ex is WinGetException or IOException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not verify {Operation} of {PackageId}", item.Kind, item.Package.Id);
            return null;
        }
    }

    private async Task RecordAsync(QueueItemViewModel item, SoftwareOperationRecord record)
    {
        try
        {
            await _history.AddAsync(record);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or DbException)
        {
            _logger.LogError(ex, "Could not save operation history");
        }

        var severity = record.Outcome switch
        {
            OperationOutcome.Succeeded => ActivitySeverity.Success,
            OperationOutcome.Failed => ActivitySeverity.Error,
            _ => ActivitySeverity.Warning,
        };
        _activity.Record(severity, $"{item.Title}: {item.StatusText}", record.Message);

        var notification = record.Outcome switch
        {
            OperationOutcome.Succeeded => NotificationSeverity.Success,
            OperationOutcome.Failed => NotificationSeverity.Error,
            _ => NotificationSeverity.Warning,
        };
        _notifications.Post(notification, $"{item.Title}: {item.StatusText}", record.Message);

        OperationCompleted?.Invoke(this, record);
    }
}
