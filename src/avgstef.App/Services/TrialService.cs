using System.Windows.Threading;
using avgstef.Core.Activity;
using avgstef.Core.Changes;
using avgstef.Core.Formatting;
using avgstef.Core.Notifications;
using avgstef.Modules.Changes;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// "Try until tomorrow": puts changes back when their time is over. It never does that during a game, and it also works when
/// avgstef was closed in between, because the time is saved with the change.
/// </summary>
public sealed class TrialService : IDisposable
{
    private readonly ChangeLedger _ledger;
    private readonly GameBoostService _boost;
    private readonly INotificationService _notifications;
    private readonly IActivityLog _activity;
    private readonly TimeProvider _time;
    private readonly ILogger<TrialService> _logger;
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal);
    private DispatcherTimer? _timer;
    private bool _working;

    public TrialService(ChangeLedger ledger, GameBoostService boost, INotificationService notifications, IActivityLog activity, TimeProvider time, ILogger<TrialService> logger)
    {
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Raised on the UI thread after changes went back.</summary>
    public event EventHandler? PutBack;

    public void Start()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _timer.Tick += (_, _) => _ = CheckAsync();
        _timer.Start();
        _ = CheckAsync();
    }

    public void Dispose() => _timer?.Stop();

    /// <summary>Puts back what is due, the last change first. A change Windows refuses is tried again at the next start.</summary>
    internal async Task CheckAsync()
    {
        if (_working || _boost.IsGameRunning)
        {
            return;
        }

        _working = true;
        try
        {
            var now = _time.GetLocalNow();
            var due = (await _ledger.ReadAsync()).Where(e => e.IsActive && e.Until <= now && !_refused.Contains(e.Id)).ToList();
            if (due.Count == 0)
            {
                return;
            }

            var back = 0;
            var restart = false;
            var failed = new List<string>();
            foreach (var entry in due)
            {
                var result = await _ledger.UndoAsync(entry);
                _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, $"Trial over: {entry.Name}", result.Message);
                if (result.Succeeded)
                {
                    back++;
                    restart |= result.NeedsRestart;
                }
                else
                {
                    _refused.Add(entry.Id);
                    failed.Add($"{entry.Name}: {result.Message}");
                }
            }

            if (back > 0)
            {
                _notifications.Post(NotificationSeverity.Success, "Trial over",
                    $"{Amount.Of(back, "change")} went back to what {Amount.Is(back, "it", "they")} {Amount.Is(back, "was", "were")}.{(restart ? " Restart the PC to finish." : string.Empty)} Apply {Amount.Is(back, "it", "them")} again in Tune to keep {Amount.Is(back, "it", "them")}.");
            }

            if (failed.Count > 0)
            {
                _notifications.Post(NotificationSeverity.Warning, $"{Amount.Of(failed.Count, "change")} from the trial still active",
                    $"{failed[0]} Put {Amount.Is(failed.Count, "it", "them")} back in Care, Changes.");
            }

            PutBack?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogError(ex, "The end of a trial could not be checked");
        }
        finally
        {
            _working = false;
        }
    }
}
