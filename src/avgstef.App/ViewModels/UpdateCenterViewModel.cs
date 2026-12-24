using avgstef.Core.Formatting;
using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Modules;
using avgstef.Core.Software;
using avgstef.Core.SystemInfo;
using avgstef.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public sealed class AppUpdateItemViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isPinned;

    public AppUpdateItemViewModel(WinGetPackage package, bool isPinned, Func<AppUpdateItemViewModel, Task> togglePin, Action selectionChanged)
    {
        Package = package;
        _isPinned = isPinned;
        _isSelected = !isPinned;
        TogglePinCommand = new AsyncRelayCommand(() => togglePin(this));
        SelectionChanged = selectionChanged;
    }

    private Action SelectionChanged { get; }

    public WinGetPackage Package { get; }

    public string Name => Package.Name;

    public string Id => Package.Id;

    public string VersionText => $"{Package.Version ?? "?"} → {Package.AvailableVersion ?? "?"}";

    public IAsyncRelayCommand TogglePinCommand { get; }

    public string PinToolTip => IsPinned ? "Pinned: never updated automatically or by Update all. Click to unpin." : "Pin to keep this version";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                SelectionChanged();
            }
        }
    }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                OnPropertyChanged(nameof(PinToolTip));
                if (value)
                {
                    IsSelected = false;
                }
            }
        }
    }
}

public sealed class WindowsUpdateRowViewModel(WindowsUpdateItem item)
{
    public WindowsUpdateItem Item { get; } = item;

    public string Title => Item.Title;

    public string Detail
    {
        get
        {
            var parts = new List<string> { Item.Kind == WindowsUpdateKind.Driver ? "Driver" : Item.IsSecurity ? "Security" : "Update" };
            if (Item.MaxDownloadBytes > 0)
            {
                parts.Add(Core.Formatting.ByteFormatter.Format(Item.MaxDownloadBytes));
            }

            if (Item.IsDownloaded)
            {
                parts.Add("downloaded");
            }

            if (Item.MayRequireRestart)
            {
                parts.Add("may need a restart");
            }

            return string.Join(" · ", parts);
        }
    }

    public string IconKey => Item.Kind == WindowsUpdateKind.Driver ? "Icon.Plug" : Item.IsSecurity ? "Icon.Shield" : "Icon.Download";
}

public sealed class UpdateHistoryRowViewModel(UpdateHistoryEntry entry)
{
    public string Title => entry.Title;

    public string DateText => entry.Date.ToString("g", CultureInfo.CurrentCulture);

    public string ResultText => entry.Result switch
    {
        UpdateHistoryResult.Succeeded => entry.IsUninstall ? "Removed" : "Installed",
        UpdateHistoryResult.SucceededWithErrors => "Installed with errors",
        UpdateHistoryResult.Failed => "Failed",
        UpdateHistoryResult.Aborted => "Cancelled",
        UpdateHistoryResult.InProgress => "In progress",
        _ => "Unknown",
    };

    public string Severity => entry.Result switch
    {
        UpdateHistoryResult.Succeeded => "Healthy",
        UpdateHistoryResult.Failed => "Error",
        UpdateHistoryResult.SucceededWithErrors or UpdateHistoryResult.Aborted => "Warning",
        _ => "Info",
    };
}

public sealed record WindowChoice(string Label, int Start, int End);

/// <summary>
/// Update Center: app updates through WinGet (with pinning and an optional maintenance window), the Windows updates
/// Windows Update offers (listed, installed by Windows Update), update history, and the check schedule.
/// Security updates are never blocked or hidden, and avgstef never restarts the PC.
/// </summary>
public sealed class UpdateCenterViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
{
    private readonly UpdateCenterService _updates;
    private readonly SoftwareQueueService _queue;
    private readonly IWindowsUpdateClient _windowsUpdate;
    private readonly ISettingsService _settings;
    private readonly IConfirmationService _confirm;
    private readonly IShellLauncher _launcher;
    private readonly INavigationService _navigation;
    private readonly IActivityLog _activity;
    private readonly ILogger<UpdateCenterViewModel> _logger;
    private readonly HeroStat[] _heroStats =
    [
        new("App updates", "—", "Icon.Package"),
        new("Windows updates", "—", "Icon.Download"),
        new("Pinned", "—", "Icon.Shield"),
        new("Last check", "—", "Icon.Clock"),
    ];

    private bool _restartPending;
    private bool _historyLoaded;
    private bool _isLoadingHistory;
    private string? _message;
    private bool _syncing;

    public UpdateCenterViewModel(
        UpdateCenterService updates,
        SoftwareQueueService queue,
        IWindowsUpdateClient windowsUpdate,
        ISettingsService settings,
        IConfirmationService confirm,
        IShellLauncher launcher,
        INavigationService navigation,
        IActivityLog activity,
        ILogger<UpdateCenterViewModel> logger)
    {
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _windowsUpdate = windowsUpdate ?? throw new ArgumentNullException(nameof(windowsUpdate));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        CheckAllCommand = new AsyncRelayCommand(CheckAllAsync, () => !IsChecking);
        CheckAppsCommand = new AsyncRelayCommand(() => _updates.CheckSoftwareAsync(), () => !_updates.IsCheckingSoftware);
        CheckWindowsCommand = new AsyncRelayCommand(() => _updates.CheckWindowsAsync(), () => !_updates.IsCheckingWindows);
        UpdateSelectedCommand = new AsyncRelayCommand(UpdateSelectedAsync, () => AppUpdates.Any(a => a.IsSelected) && !_queue.IsBusy);
        UpdateAllCommand = new AsyncRelayCommand(UpdateAllAsync, () => AppUpdates.Any(a => !a.IsPinned) && !_queue.IsBusy);
        OpenWindowsUpdateCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.WindowsUpdateSettings).Message);
        OpenHistoryInWindowsCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.WindowsUpdateHistory).Message);
        LoadHistoryCommand = new AsyncRelayCommand(LoadHistoryAsync, () => !_isLoadingHistory);
        OpenSoftwareCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Software));
        SetIntervalCommand = new AsyncRelayCommand<string>(v => SaveScheduleAsync(interval: int.Parse(v ?? "24", CultureInfo.InvariantCulture)));
        SetModeCommand = new AsyncRelayCommand<string>(v => SaveScheduleAsync(mode: Enum.Parse<SoftwareUpdateMode>(v ?? nameof(SoftwareUpdateMode.Notify))));
        SetWindowCommand = new AsyncRelayCommand<WindowChoice>(w => w is null ? Task.CompletedTask : SaveScheduleAsync(start: w.Start, end: w.End));

        _updates.Changed += (_, _) => Sync();
        _queue.Items.CollectionChanged += (_, _) => RefreshCommands();
    }

    public IReadOnlyList<HeroStat> HeroStats => _heroStats;

    public ObservableCollection<AppUpdateItemViewModel> AppUpdates { get; } = [];

    public ObservableCollection<WindowsUpdateRowViewModel> WindowsUpdates { get; } = [];

    public ObservableCollection<UpdateHistoryRowViewModel> History { get; } = [];

    public ObservableCollection<QueueItemViewModel> Queue => _queue.Items;

    public IReadOnlyList<WindowChoice> WindowChoices { get; } =
    [
        new("Lunch · 12–14", 12, 14),
        new("Evening · 18–21", 18, 21),
        new("Night · 1–5", 1, 5),
    ];

    public IAsyncRelayCommand CheckAllCommand { get; }

    public IAsyncRelayCommand CheckAppsCommand { get; }

    public IAsyncRelayCommand CheckWindowsCommand { get; }

    public IAsyncRelayCommand UpdateSelectedCommand { get; }

    public IAsyncRelayCommand UpdateAllCommand { get; }

    public IRelayCommand OpenWindowsUpdateCommand { get; }

    public IRelayCommand OpenHistoryInWindowsCommand { get; }

    public IAsyncRelayCommand LoadHistoryCommand { get; }

    public IRelayCommand OpenSoftwareCommand { get; }

    public IAsyncRelayCommand<string> SetIntervalCommand { get; }

    public IAsyncRelayCommand<string> SetModeCommand { get; }

    public IAsyncRelayCommand<WindowChoice> SetWindowCommand { get; }

    public bool IsChecking => _updates.IsCheckingSoftware || _updates.IsCheckingWindows;

    public bool IsCheckingApps => _updates.IsCheckingSoftware;

    public bool IsCheckingWindows => _updates.IsCheckingWindows;

    public bool RestartPending { get => _restartPending; private set => SetProperty(ref _restartPending, value); }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public string AppStatus => _updates.IsCheckingSoftware
        ? "Checking WinGet for app updates…"
        : _updates.SoftwareError ?? (_updates.LastChecked is null
            ? "Not checked yet."
            : AppUpdates.Count == 0 ? "All your apps are up to date." : $"{Amount.Of(AppUpdates.Count, "app update")} available.");

    public string WindowsStatus => _updates.IsCheckingWindows
        ? "Asking Windows Update… this can take a minute."
        : _updates.WindowsError ?? (_updates.WindowsScan is null
            ? "Not checked yet. avgstef lists what Windows Update offers; installing happens in Windows Update."
            : WindowsUpdates.Count == 0 ? "Windows is up to date." : $"Windows Update offers {Amount.Of(WindowsUpdates.Count, "update")}.");

    public string LastCheckedText => _updates.LastChecked is { } last
        ? "Last checked " + last.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
        : "Not checked yet";

    public bool HasHistory => History.Count > 0;

    // Schedule (bound by segment buttons through EqualsToBool)
    public int IntervalHours => _settings.Current.UpdateCheckIntervalHours;

    public SoftwareUpdateMode Mode => _settings.Current.SoftwareUpdateMode;

    public bool IncludeWindowsUpdate
    {
        get => _settings.Current.IncludeWindowsUpdateInChecks;
        set
        {
            if (!_syncing && value != _settings.Current.IncludeWindowsUpdateInChecks)
            {
                _ = SaveScheduleAsync(includeWindows: value);
            }
        }
    }

    public string WindowText
    {
        get
        {
            var s = _settings.Current;
            return string.Create(CultureInfo.CurrentCulture, $"{s.MaintenanceWindowStartHour:00}:00–{s.MaintenanceWindowEndHour:00}:00");
        }
    }

    public void OnNavigatedTo()
    {
        RestartPending = _windowsUpdate.IsRestartPending();
        Sync();
        if (_updates.LastChecked is null && !_updates.IsCheckingSoftware && _updates.SoftwareUpdates.Count == 0)
        {
            _ = _updates.CheckSoftwareAsync();
        }
    }

    public void OnNavigatedFrom()
    {
    }

    internal void Sync()
    {
        _syncing = true;
        try
        {
            var selected = AppUpdates.Where(a => a.IsSelected).Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hadItems = AppUpdates.Count > 0;
            AppUpdates.Clear();
            foreach (var package in _updates.SoftwareUpdates.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var pinned = _updates.IsPinned(package.Id);
                var item = new AppUpdateItemViewModel(package, pinned, TogglePinAsync, RefreshCommands);
                if (hadItems && !pinned)
                {
                    item.IsSelected = selected.Contains(package.Id);
                }

                AppUpdates.Add(item);
            }

            WindowsUpdates.Clear();
            if (_updates.WindowsScan is { } scan)
            {
                foreach (var update in scan.Updates.OrderByDescending(u => u.IsSecurity).ThenBy(u => u.Kind))
                {
                    WindowsUpdates.Add(new WindowsUpdateRowViewModel(update));
                }
            }

            OnPropertyChanged(nameof(IsChecking));
            OnPropertyChanged(nameof(IsCheckingApps));
            OnPropertyChanged(nameof(IsCheckingWindows));
            OnPropertyChanged(nameof(AppStatus));
            OnPropertyChanged(nameof(WindowsStatus));
            OnPropertyChanged(nameof(LastCheckedText));
            OnPropertyChanged(nameof(IntervalHours));
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(IncludeWindowsUpdate));
            OnPropertyChanged(nameof(WindowText));
            RefreshCommands();
            UpdateHero();
        }
        finally
        {
            _syncing = false;
        }
    }

    private async Task CheckAllAsync()
    {
        RestartPending = _windowsUpdate.IsRestartPending();
        await Task.WhenAll(_updates.CheckSoftwareAsync(), _updates.CheckWindowsAsync());
    }

    private async Task TogglePinAsync(AppUpdateItemViewModel item)
    {
        await _updates.SetPinnedAsync(item.Id, !item.IsPinned);
        Message = item.IsPinned ? $"{item.Name} is unpinned." : $"{item.Name} is pinned and will keep its current version.";
    }

    private Task UpdateSelectedAsync() => UpdateAsync(AppUpdates.Where(a => a.IsSelected).ToList());

    private Task UpdateAllAsync() => UpdateAsync(AppUpdates.Where(a => !a.IsPinned).ToList());

    private async Task UpdateAsync(IReadOnlyList<AppUpdateItemViewModel> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var names = string.Join("\n", items.Take(12).Select(i => $"• {i.Name}  {i.VersionText}"));
        if (items.Count > 12)
        {
            names += $"\n…and {items.Count - 12} more";
        }

        if (!await _confirm.ConfirmAsync($"Update {Amount.Of(items.Count, "app")}?", names + "\n\nEach update is verified afterwards. Pinned apps are not included.", "Update"))
        {
            return;
        }

        foreach (var item in items)
        {
            _queue.Enqueue(SoftwareOperationKind.Upgrade, item.Package);
        }

        _activity.Record(ActivitySeverity.Info, $"Queued {Amount.Of(items.Count, "app update")} from the Update Center");
        Message = "Updates are running below. You can keep using avgstef.";
        RefreshCommands();
        await _queue.WhenIdle;
        await _updates.CheckSoftwareAsync();
    }

    private async Task LoadHistoryAsync()
    {
        _isLoadingHistory = true;
        LoadHistoryCommand.NotifyCanExecuteChanged();
        try
        {
            var entries = await _windowsUpdate.GetHistoryAsync(60);
            History.Clear();
            foreach (var entry in entries)
            {
                History.Add(new UpdateHistoryRowViewModel(entry));
            }

            _historyLoaded = true;
            if (History.Count == 0)
            {
                Message = "Windows Update has no history on this PC.";
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            _logger.LogWarning(ex, "Loading update history failed");
            Message = "Update history could not be read: " + PlainError.Explain(ex);
        }
        finally
        {
            _isLoadingHistory = false;
            LoadHistoryCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(HasHistory));
        }
    }

    public bool HistoryLoaded => _historyLoaded;

    private Task SaveScheduleAsync(int? interval = null, bool? includeWindows = null, SoftwareUpdateMode? mode = null, int? start = null, int? end = null)
    {
        var s = _settings.Current;
        return _updates.SaveScheduleAsync(
            interval ?? s.UpdateCheckIntervalHours,
            includeWindows ?? s.IncludeWindowsUpdateInChecks,
            mode ?? s.SoftwareUpdateMode,
            start ?? s.MaintenanceWindowStartHour,
            end ?? s.MaintenanceWindowEndHour);
    }

    private void RefreshCommands()
    {
        CheckAllCommand.NotifyCanExecuteChanged();
        CheckAppsCommand.NotifyCanExecuteChanged();
        CheckWindowsCommand.NotifyCanExecuteChanged();
        UpdateSelectedCommand.NotifyCanExecuteChanged();
        UpdateAllCommand.NotifyCanExecuteChanged();
    }

    private void UpdateHero()
    {
        var culture = CultureInfo.CurrentCulture;
        _heroStats[0].Value = _updates.LastChecked is null && AppUpdates.Count == 0 ? "—" : AppUpdates.Count.ToString(culture);
        _heroStats[1].Value = _updates.WindowsScan is null ? "Not checked" : WindowsUpdates.Count.ToString(culture);
        _heroStats[2].Value = _settings.Current.PinnedPackageIds.Count.ToString(culture);
        _heroStats[3].Value = _updates.LastChecked is { } last ? last.ToLocalTime().ToString("t", culture) : "Never";
    }
}
