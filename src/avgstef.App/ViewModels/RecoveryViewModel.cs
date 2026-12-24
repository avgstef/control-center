using avgstef.Core.Formatting;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Debloat;
using avgstef.Core.Modules;
using avgstef.Core.Notifications;
using avgstef.Core.Optimization;
using avgstef.Core.Recovery;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Optimization;
using avgstef.Modules.Recovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public sealed class BackupItemViewModel
{
    public BackupItemViewModel(BackupEntry entry, IAsyncRelayCommand restore, IRelayCommand open, IAsyncRelayCommand delete)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        RestoreCommand = restore;
        OpenCommand = open;
        DeleteCommand = delete;
    }

    public BackupEntry Entry { get; }

    public string Title => Entry.Title;

    public string IconKey => Entry.Kind switch
    {
        BackupKind.Registry => "Icon.Sliders",
        BackupKind.Drivers => "Icon.Plug",
        _ => "Icon.Restore",
    };

    public string Detail => Entry.Kind switch
    {
        BackupKind.Registry => $"{Amount.Of(Entry.ItemCount, "key file")} · {Core.Formatting.ByteFormatter.Format(Entry.SizeBytes)}",
        BackupKind.Drivers => $"{Amount.Of(Entry.ItemCount, "driver package")} · {Core.Formatting.ByteFormatter.Format(Entry.SizeBytes)}",
        _ => "avgstef settings, applied tweaks and removed apps",
    };

    public string TimeText => Entry.Created.ToString("g", CultureInfo.CurrentCulture);

    public string RestoreText => Entry.Kind == BackupKind.Snapshot ? "Review & restore" : "Restore";

    public IAsyncRelayCommand RestoreCommand { get; }

    public IRelayCommand OpenCommand { get; }

    public IAsyncRelayCommand DeleteCommand { get; }
}

/// <summary>
/// Recovery Center: Windows restore points, avgstef's own undo information, and backups of registry settings,
/// drivers and configuration. It is explicit about what each mechanism can and cannot bring back.
/// </summary>
public sealed class RecoveryViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
{
    private HeroStat[]? _heroStats;

    /// <summary>Live figures for the page hero; created on first use and kept up to date from this view model's own changes.</summary>
    public IReadOnlyList<HeroStat> HeroStats
    {
        get
        {
            if (_heroStats is null)
            {
                _heroStats =
                [
                new("Restore point", "—", "Icon.Clock"),
                new("Backups", "—", "Icon.Folder"),
                new("Undoable tweaks", "—", "Icon.Bolt"),
                new("Removed apps", "—", "Icon.Trash"),
                ];
                PropertyChanged += (_, _) => RefreshHeroStats();
                Backups.CollectionChanged += OnHeroCollectionChanged;
                RefreshHeroStats();
            }

            return _heroStats;
        }
    }

    private void OnHeroCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshHeroStats();

    private void RefreshHeroStats()
    {
        if (_heroStats is null)
        {
            return;
        }

        _heroStats[0].Value = HeroStat.Show(LatestRestorePoint);
        _heroStats[1].Value = HeroStat.Show(Backups.Count.ToString(CultureInfo.CurrentCulture));
        _heroStats[2].Value = HeroStat.Show(UndoableTweaks.ToString(CultureInfo.CurrentCulture));
        _heroStats[3].Value = HeroStat.Show(RemovedApps.ToString(CultureInfo.CurrentCulture));
    }

    private readonly RecoveryService _recovery;
    private readonly IRestorePointService _restorePoints;
    private readonly TweakEngine _tweaks;
    private readonly IAppRemovalStore _removals;
    private readonly IConfirmationService _confirm;
    private readonly IShellLauncher _launcher;
    private readonly IElevationService _elevation;
    private readonly INavigationService _navigation;
    private readonly IActivityLog _activity;
    private readonly INotificationService _notifications;
    private readonly ILogger<RecoveryViewModel> _logger;

    private bool _isBusy;
    private string? _progressText;
    private string? _message;
    private string _restorePointStatus = "Checking System Restore…";
    private string _latestRestorePoint = string.Empty;
    private int _undoableTweaks;
    private int _removedApps;

    public RecoveryViewModel(
        RecoveryService recovery,
        IRestorePointService restorePoints,
        TweakEngine tweaks,
        IAppRemovalStore removals,
        IConfirmationService confirm,
        IShellLauncher launcher,
        IElevationService elevation,
        INavigationService navigation,
        IActivityLog activity,
        INotificationService notifications,
        ILogger<RecoveryViewModel> logger)
    {
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
        _restorePoints = restorePoints ?? throw new ArgumentNullException(nameof(restorePoints));
        _tweaks = tweaks ?? throw new ArgumentNullException(nameof(tweaks));
        _removals = removals ?? throw new ArgumentNullException(nameof(removals));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        CreateRestorePointCommand = new AsyncRelayCommand(CreateRestorePointAsync, () => IsElevated && !IsBusy);
        OpenSystemRestoreCommand = new RelayCommand(() => Report(_launcher.Launch(SystemTool.SystemRestore)));
        OpenSystemProtectionCommand = new RelayCommand(() => Report(_launcher.Launch(SystemTool.SystemProtection)));
        BackupRegistryCommand = new AsyncRelayCommand(() => RunAsync("Backing up registry settings…", "Registry backup", ct => _recovery.BackupRegistryAsync(ct)), () => !IsBusy);
        BackupDriversCommand = new AsyncRelayCommand(() => RunAsync("Exporting drivers (this can take a minute)…", "Driver backup", ct => _recovery.BackupDriversAsync(ct)), () => IsElevated && !IsBusy);
        SnapshotCommand = new AsyncRelayCommand(() => RunAsync("Saving a configuration snapshot…", "Configuration snapshot", ct => _recovery.CreateSnapshotAsync(ct)), () => !IsBusy);
        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        RestartAsAdminCommand = new AsyncRelayCommand(RestartAsAdminAsync);
        OpenOptimizationCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Optimization));
        OpenDebloatCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Debloat));
        OpenBackupFolderCommand = new RelayCommand(() =>
        {
            Directory.CreateDirectory(_recovery.BackupRoot);
            Report(_launcher.OpenFolder(_recovery.BackupRoot));
        });
    }

    public ObservableCollection<BackupItemViewModel> Backups { get; } = new();

    public IAsyncRelayCommand CreateRestorePointCommand { get; }

    public IRelayCommand OpenSystemRestoreCommand { get; }

    public IRelayCommand OpenSystemProtectionCommand { get; }

    public IAsyncRelayCommand BackupRegistryCommand { get; }

    public IAsyncRelayCommand BackupDriversCommand { get; }

    public IAsyncRelayCommand SnapshotCommand { get; }

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand RestartAsAdminCommand { get; }

    public IRelayCommand OpenOptimizationCommand { get; }

    public IRelayCommand OpenDebloatCommand { get; }

    public IRelayCommand OpenBackupFolderCommand { get; }

    public bool IsElevated => _elevation.IsElevated;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CreateRestorePointCommand.NotifyCanExecuteChanged();
                BackupRegistryCommand.NotifyCanExecuteChanged();
                BackupDriversCommand.NotifyCanExecuteChanged();
                SnapshotCommand.NotifyCanExecuteChanged();
                RefreshCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? ProgressText { get => _progressText; private set => SetProperty(ref _progressText, value); }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public string RestorePointStatus { get => _restorePointStatus; private set => SetProperty(ref _restorePointStatus, value); }

    public string LatestRestorePoint { get => _latestRestorePoint; private set => SetProperty(ref _latestRestorePoint, value); }

    public int UndoableTweaks { get => _undoableTweaks; private set => SetProperty(ref _undoableTweaks, value); }

    public int RemovedApps { get => _removedApps; private set => SetProperty(ref _removedApps, value); }

    public void OnNavigatedTo() => _ = LoadAsync();

    public void OnNavigatedFrom()
    {
    }

    internal async Task LoadAsync()
    {
        try
        {
            var status = await _restorePoints.GetStatusAsync();
            RestorePointStatus = status.Message;
            LatestRestorePoint = status.Latest is { } latest
                ? $"Latest: {latest.Description} · {latest.Created?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "unknown date"}"
                : string.Empty;

            UndoableTweaks = (await _tweaks.GetStatusAsync(TweakCatalog.All)).Count(s => s.HasBackup);
            RemovedApps = (await _removals.GetRemovedAsync()).Count;
            LoadBackups();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.Data.Common.DbException)
        {
            _logger.LogError(ex, "Recovery status could not be read");
            Message = "Recovery information could not be read: " + PlainError.Explain(ex);
        }
    }

    internal async Task RestoreAsync(BackupItemViewModel item)
    {
        switch (item.Entry.Kind)
        {
            case BackupKind.Registry:
                if (await _confirm.ConfirmAsync("Restore registry settings?",
                        $"The values saved on {item.TimeText} will be written back to the registry. Values created after the backup are not removed. Changes may need Explorer to restart or a sign-out.",
                        "Restore", isDestructive: true))
                {
                    await RunAsync("Importing registry settings…", "Registry restore", ct => _recovery.RestoreRegistryAsync(item.Entry, ct));
                }

                break;

            case BackupKind.Drivers:
                if (await _confirm.ConfirmAsync("Restore drivers?",
                        $"The {Amount.Of(item.Entry.ItemCount, "driver package")} from {item.TimeText} will be added back to Windows' driver store and installed where they match a device. Windows keeps newer drivers it considers better.",
                        "Restore drivers", isDestructive: true))
                {
                    await RunAsync("Adding drivers back to Windows…", "Driver restore", ct => _recovery.RestoreDriversAsync(item.Entry, ct));
                }

                break;

            default:
                await RestoreSnapshotAsync(item);
                break;
        }
    }

    private async Task RestoreSnapshotAsync(BackupItemViewModel item)
    {
        ConfigurationSnapshot snapshot;
        IReadOnlyList<SnapshotAction> plan;
        try
        {
            snapshot = await _recovery.LoadSnapshotAsync(item.Entry.Path);
            plan = await _recovery.PlanRestoreAsync(snapshot);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            Message = "The snapshot could not be read: " + PlainError.Explain(ex);
            return;
        }

        var actionable = plan.Where(a => a.Kind != SnapshotActionKind.CannotRestore).ToList();
        if (actionable.Count == 0)
        {
            Message = plan.Count == 0
                ? "Your configuration already matches this snapshot."
                : string.Join("\n", plan.Select(a => a.Description));
            return;
        }

        var preview = string.Join("\n", plan.Take(14).Select(a => (a.Kind == SnapshotActionKind.CannotRestore ? "– " : "• ") + a.Description));
        if (!await _confirm.ConfirmAsync($"Restore the configuration from {item.TimeText}?",
                $"{preview}\n\nEach tweak is verified after it changes, and can be undone again in Optimization.", "Restore configuration"))
        {
            return;
        }

        await RunAsync("Restoring configuration…", "Configuration restore", ct => _recovery.ExecuteRestoreAsync(snapshot, actionable, ct));
    }

    private async Task DeleteAsync(BackupItemViewModel item)
    {
        if (!await _confirm.ConfirmAsync($"Delete this {item.Title.ToLowerInvariant()}?", $"The backup from {item.TimeText} will be deleted permanently.", "Delete", isDestructive: true))
        {
            return;
        }

        var result = _recovery.Delete(item.Entry);
        Message = result.Message;
        LoadBackups();
    }

    private async Task CreateRestorePointAsync()
    {
        await RunAsync("Asking Windows to create a restore point…", "Restore point", async ct =>
        {
            var result = await _restorePoints.CreateAsync("avgstef: manual restore point", ct);
            return new RecoveryResult(result.Succeeded, result.Message);
        });
    }

    private async Task RunAsync(string progress, string title, Func<CancellationToken, Task<RecoveryResult>> action)
    {
        IsBusy = true;
        ProgressText = progress;
        RecoveryResult result;
        try
        {
            result = await action(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException or System.Data.Common.DbException)
        {
            _logger.LogError(ex, "{RecoveryAction} failed", title);
            result = new RecoveryResult(false, PlainError.Explain(ex));
        }
        finally
        {
            ProgressText = null;
            IsBusy = false;
        }

        Message = result.Message;
        _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, title, result.Message);
        _notifications.Post(result.Succeeded ? NotificationSeverity.Success : NotificationSeverity.Error, title, result.Message);
        await LoadAsync();
    }

    private async Task RestartAsAdminAsync()
    {
        if (await _confirm.ConfirmAsync("Restart avgstef as administrator?", "Windows will ask for permission. Restore points and driver backups need administrator rights.", "Restart"))
        {
            var result = _elevation.RestartElevated();
            if (!result.Succeeded)
            {
                Message = result.Message;
            }
        }
    }

    private void LoadBackups()
    {
        Backups.Clear();
        foreach (var entry in _recovery.ListBackups())
        {
            BackupItemViewModel? item = null;
            item = new BackupItemViewModel(
                entry,
                new AsyncRelayCommand(() => RestoreAsync(item!)),
                new RelayCommand(() => Report(_launcher.OpenFolder(Directory.Exists(entry.Path) ? entry.Path : Path.GetDirectoryName(entry.Path)!))),
                new AsyncRelayCommand(() => DeleteAsync(item!)));
            Backups.Add(item);
        }
    }

    private void Report(Core.Results.OperationResult result)
    {
        if (!result.Succeeded)
        {
            Message = result.Message;
        }
    }
}
