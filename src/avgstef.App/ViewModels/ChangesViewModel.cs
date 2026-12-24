using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.Core.Activity;
using avgstef.Core.Changes;
using avgstef.Core.Formatting;
using avgstef.Core.Notifications;
using avgstef.Core.Results;
using avgstef.Modules.Changes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>One change in the list.</summary>
public sealed class ChangeItem(ChangeEntry entry, Func<ChangeItem, Task> undo, Action<ChangeItem> keep)
{
    public ChangeEntry Entry { get; } = entry;

    public string Name => Entry.Name;

    public string Detail => Entry.Detail;

    public bool HasDetail => Entry.Detail.Length > 0;

    public string IconKey => Entry.Kind switch
    {
        ChangeKind.Tweak => "Icon.Bolt",
        ChangeKind.RemovedApp => "Icon.Trash",
        ChangeKind.WindowsLook => "Icon.Brush",
        ChangeKind.StartupApp => "Icon.Rocket",
        _ => "Icon.Network",
    };

    public string TimeText => Entry.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);

    public bool CanUndo => Entry.IsActive;

    public bool IsTrial => Entry is { IsActive: true, Until: not null };

    public string StateText => Entry.UndoneAt is { } undone ? $"Put back {undone.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}"
        : Entry.Until is { } until ? $"On trial until {until.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}" : string.Empty;

    public bool HasState => StateText.Length > 0;

    public IAsyncRelayCommand UndoCommand => field ??= new AsyncRelayCommand(() => undo(this));

    public IRelayCommand KeepCommand => field ??= new RelayCommand(() => keep(this));
}

/// <summary>The changes of one day.</summary>
public sealed class ChangeDay(DateTime date, string title, Func<ChangeDay, Task> undo) : ObservableObject
{
    public DateTime Date { get; } = date;

    public string Title { get; } = title;

    public ObservableCollection<ChangeItem> Items { get; } = [];

    public int Active => Items.Count(i => i.CanUndo);

    public bool CanUndo => Active > 1;

    public IAsyncRelayCommand UndoCommand => field ??= new AsyncRelayCommand(() => undo(this));

    internal void Show(IReadOnlyList<ChangeItem> items)
    {
        ListUpdate.Apply(Items, items, i => i.Entry.Id, (old, now) => old.Entry.ShowsTheSameAs(now.Entry));
        OnPropertyChanged(nameof(CanUndo));
    }
}

/// <summary>Care, Changes: everything avgstef changed on this PC, with a way back for one change, one day or all of it.</summary>
public sealed class ChangesViewModel : ObservableObject, IPageLifecycle
{
    private readonly ChangeLedger _ledger;
    private readonly IConfirmationService _confirm;
    private readonly INotificationService _notifications;
    private readonly IActivityLog _activity;
    private readonly TimeProvider _time;
    private IReadOnlyList<ChangeEntry> _entries = [];
    private IReadOnlyList<ChangeEntry>? _sample;
    private bool _showUndone;
    private bool _isBusy;
    private bool _isLoaded;
    private string? _message;

    public ChangesViewModel(ChangeLedger ledger, TrialService trials, IConfirmationService confirm, INotificationService notifications, IActivityLog activity, TimeProvider time)
    {
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        ArgumentNullException.ThrowIfNull(trials);
        trials.PutBack += (_, _) => _ = LoadAsync();
        UndoAllCommand = new AsyncRelayCommand(() => UndoManyAsync("Put everything back?", _entries.Where(e => e.IsActive).ToList()), () => !_isBusy && ActiveCount > 0);
        KeepAllCommand = new RelayCommand(KeepAll, () => TrialCount > 0);
    }

    public ObservableCollection<ChangeDay> Days { get; } = [];

    public IAsyncRelayCommand UndoAllCommand { get; }

    public IRelayCommand KeepAllCommand { get; }

    public int ActiveCount => _entries.Count(e => e.IsActive);

    public int TrialCount => _entries.Count(e => e is { IsActive: true, Until: not null });

    public bool HasTrial => TrialCount > 0;

    public string TrialText => _entries.Where(e => e is { IsActive: true, Until: not null }).Select(e => e.Until!.Value).DefaultIfEmpty().Min() is var until && HasTrial
        ? Trial.Summary(TrialCount, until.ToLocalTime(), _time.GetLocalNow())
        : string.Empty;

    public string Headline => !_isLoaded ? "Reading the changes" : ActiveCount == 0 ? "Nothing on this PC is changed by avgstef" : $"{Amount.Of(ActiveCount, "change")} by avgstef {Amount.Is(ActiveCount)} active";

    public bool IsEmpty => _isLoaded && Days.Count == 0;

    /// <summary>Also lists what is already put back.</summary>
    public bool ShowUndone
    {
        get => _showUndone;
        set
        {
            if (SetProperty(ref _showUndone, value))
            {
                Show();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                UndoAllCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public void OnNavigatedTo() => _ = LoadAsync();

    public void OnNavigatedFrom() => Message = null;

    internal async Task LoadAsync()
    {
        try
        {
            _entries = DemoMode.IsOn ? _sample ??= DemoChanges.All(_time.GetLocalNow()) : await Task.Run(() => _ledger.ReadAsync());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Message = "The changes could not be read: " + PlainError.Explain(ex);
        }

        _isLoaded = true;
        Show();
    }

    private void Show()
    {
        var today = _time.GetLocalNow().Date;
        var days = _entries.Where(e => e.IsActive || _showUndone).GroupBy(e => e.At.LocalDateTime.Date).OrderByDescending(g => g.Key).ToList();

        // Only what is different changes, so the page can show where a row went and what moved up.
        var kept = days.Select(g => TitleOf(g.Key, today) is var title && Days.FirstOrDefault(d => d.Date == g.Key && d.Title == title) is { } known ? known : new ChangeDay(g.Key, title, UndoDayAsync)).ToList();
        for (var i = 0; i < kept.Count; i++)
        {
            kept[i].Show(days[i].OrderByDescending(e => e.At).Select(e => new ChangeItem(e, UndoOneAsync, Keep)).ToList());
        }

        ListUpdate.Apply(Days, kept, d => d, (_, _) => true);
        OnPropertyChanged(string.Empty);
        UndoAllCommand.NotifyCanExecuteChanged();
        KeepAllCommand.NotifyCanExecuteChanged();
    }

    private static string TitleOf(DateTime day, DateTime today) => day == today ? "Today"
        : day == today.AddDays(-1) ? "Yesterday"
        : day.ToString(day.Year == today.Year ? "dddd, d MMMM" : "D", CultureInfo.CurrentCulture);

    private Task UndoDayAsync(ChangeDay day)
        => UndoManyAsync($"Put back the changes of {char.ToLower(day.Title[0], CultureInfo.CurrentCulture) + day.Title[1..]}?", day.Items.Where(i => i.CanUndo).Select(i => i.Entry).ToList());

    private void Keep(ChangeItem item)
    {
        _ledger.Keep([item.Entry.Id]);
        _ = LoadAsync();
    }

    private void KeepAll()
    {
        _ledger.Keep(_entries.Where(e => e.Until is not null).Select(e => e.Id).ToList());
        _ = LoadAsync();
    }

    private async Task UndoOneAsync(ChangeItem item)
    {
        if (await _confirm.ConfirmAsync($"Put “{item.Name}” back?", $"{(item.HasDetail ? item.Detail + ".\n\n" : string.Empty)}avgstef writes back what was there before and checks it.", "Put back"))
        {
            await UndoAsync([item.Entry]);
        }
    }

    private async Task UndoManyAsync(string question, IReadOnlyList<ChangeEntry> entries)
    {
        var list = string.Join("\n", entries.Take(40).Select(e => "• " + e.Name)) + (entries.Count > 40 ? $"\n… and {entries.Count - 40} more" : string.Empty);
        if (entries.Count > 0 && await _confirm.ConfirmAsync(question, $"{list}\n\nEach one is written back and checked. One that Windows refuses stays in the list and does not stop the others.", $"Put back {Amount.Of(entries.Count, "change")}"))
        {
            await UndoAsync(entries);
        }
    }

    private async Task UndoAsync(IReadOnlyList<ChangeEntry> entries)
    {
        if (DemoMode.IsOn)
        {
            // Only the sample list changes, so the page can be tried out.
            var ids = entries.Select(e => e.Id).ToHashSet();
            _sample = _entries.Select(e => e.Clone()).ToList();
            foreach (var entry in _sample.Where(e => ids.Contains(e.Id)))
            {
                entry.UndoneAt = _time.GetLocalNow();
            }

            await LoadAsync();
            Message = Film.IsOn ? $"{Amount.Of(entries.Count, "change")} put back and checked." : "Taken off the list. This is the demo, so nothing on your PC was changed.";
            return;
        }

        IsBusy = true;
        var back = 0;
        var restart = false;
        var failed = new List<string>();
        try
        {
            // The last change goes back first, because a later one can build on an earlier one.
            foreach (var entry in entries.OrderByDescending(e => e.At))
            {
                Message = $"Putting back {entry.Name}";
                var result = await _ledger.UndoAsync(entry);
                _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, $"Put back: {entry.Name}", result.Message);
                if (result.Succeeded)
                {
                    back++;
                    restart |= result.NeedsRestart;
                }
                else
                {
                    failed.Add(result.Message);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failed.Add(PlainError.Explain(ex));
        }
        finally
        {
            IsBusy = false;
        }

        await LoadAsync();
        var done = back == 0 ? string.Empty : $"{Amount.Of(back, "change")} put back and checked.{(restart ? " Restart the PC to finish." : string.Empty)}";
        Message = string.Join("\n", new[] { done }.Concat(failed).Where(t => t.Length > 0));
        if (entries.Count > 1)
        {
            _notifications.Post(failed.Count == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning, failed.Count == 0 ? "Changes put back" : $"{Amount.Of(failed.Count, "change")} could not be put back", Message);
        }
    }
}
