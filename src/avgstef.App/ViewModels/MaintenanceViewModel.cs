using avgstef.Modules.Changes;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Formatting;
using avgstef.Core.Maintenance;
using avgstef.Core.Notifications;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Maintenance;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public sealed class CleanupCategoryViewModel : ObservableObject
{
    private bool _isSelected;
    private CleanupScanResult? _scan;

    public CleanupCategoryViewModel(CleanupRule rule, bool canRun, Action changed)
    {
        Rule = rule;
        CanRun = canRun;
        _isSelected = rule.SelectedByDefault && canRun;
        Changed = changed;
    }

    private Action Changed { get; }

    public CleanupRule Rule { get; }

    public string Name => Rule.Name;

    public string Description => Rule.Description;

    public string IconKey => Rule.IconKey;

    /// <summary>False when the rule needs administrator rights avgstef does not have.</summary>
    public bool CanRun { get; }

    public CleanupScanResult? Scan
    {
        get => _scan;
        set
        {
            if (SetProperty(ref _scan, value))
            {
                OnPropertyChanged(nameof(SizeText));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(IsAvailable));
                OnPropertyChanged(nameof(Bytes));
            }
        }
    }

    public long Bytes => _scan is { IsBlocked: false } scan ? scan.Bytes : 0;

    public bool IsAvailable => CanRun && _scan is { IsBlocked: false, FileCount: > 0 };

    public string SizeText => _scan is null ? "—" : _scan.IsBlocked ? "In use" : ByteFormatter.Format(_scan.Bytes);

    public string StatusText => !CanRun
        ? "Needs administrator rights"
        : _scan is null
            ? "Not scanned yet"
            : _scan.BlockedReason ?? (_scan.FileCount == 0
                ? "Nothing to clean"
                : $"{Amount.Of(_scan.FileCount, "file")}{(_scan.Truncated ? " (first 200,000)" : string.Empty)}");

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value && CanRun))
            {
                Changed();
            }
        }
    }
}

public sealed class StartupItemViewModel : ObservableObject
{
    private bool _isEnabled;

    public StartupItemViewModel(StartupItem item, bool canChange, Func<StartupItemViewModel, bool, Task> toggle)
    {
        Item = item;
        _isEnabled = item.IsEnabled;
        CanChange = canChange;
        ToggleCommand = new AsyncRelayCommand(() => toggle(this, !_isEnabled), () => CanChange);
    }

    public StartupItem Item { get; set; }

    public string Name => Item.Name;

    public string Publisher => Item.Publisher ?? "Unknown publisher";

    public string LocationText => Item.LocationText;

    public string Command => Item.Command;

    public bool CanChange { get; }

    public IAsyncRelayCommand ToggleCommand { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value))
            {
                OnPropertyChanged(nameof(StateText));
            }
        }
    }

    public string StateText => _isEnabled ? "Starts with Windows" : "Turned off";

    /// <summary>Re-reads the switch after a cancelled or refused change, so it shows the real state again.</summary>
    public void RefreshState() => OnPropertyChanged(nameof(IsEnabled));
}

public sealed class LargeFileViewModel(LargeFile file, IRelayCommand reveal, IAsyncRelayCommand recycle)
{
    public LargeFile File { get; } = file;

    public string Name => File.Name;

    public string Folder => File.Folder;

    public string SizeText => ByteFormatter.Format(File.Bytes);

    public string DateText => File.LastWriteUtc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);

    public IRelayCommand RevealCommand { get; } = reveal;

    public IAsyncRelayCommand RecycleCommand { get; } = recycle;
}

public sealed class DriveUsageViewModel(DriveSnapshot drive)
{
    public string Name => string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.RootPath : $"{drive.VolumeLabel} ({drive.RootPath.TrimEnd('\\')})";

    public double UsagePercent => drive.UsagePercent;

    public string RootPath => drive.RootPath;

    public string FreeText => ByteFormatter.Format(drive.FreeBytes);

    public string Detail => $"{FreeText} free of {ByteFormatter.Format(drive.TotalBytes)}";

    public bool IsLow => drive.FreePercent < 10;
}

/// <summary>
/// Maintenance: preview-first cleanup of temporary files and caches, the Recycle Bin, startup apps, large files and a
/// storage overview. No registry cleaning, no system files, and nothing is deleted without being shown first.
/// </summary>
public sealed class MaintenanceViewModel : ObservableObject, IPageLifecycle, IHasHeroStats, IPageWithSections
{
    private readonly CleanupService _cleanup;
    private readonly IRecycleBin _recycleBin;
    private readonly IStartupManager _startup;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IElevationService _elevation;
    private readonly IShellLauncher _launcher;
    private readonly IConfirmationService _confirm;
    private readonly IFileDialogService _files;
    private readonly ISettingsService _settings;
    private readonly IActivityLog _activity;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly ILogger<MaintenanceViewModel> _logger;
    private readonly HeroStat[] _heroStats =
    [
        new("Can be freed", "—", "Icon.Sparkle"),
        new("Startup apps on", "—", "Icon.Bolt"),
        new("Free on system drive", "—", "Icon.Storage"),
        new("Last cleanup", "—", "Icon.Clock"),
    ];

    private string _selectedTab = "cleanup";
    private bool _isBusy;
    private bool _hasScanned;
    private string? _message;
    private string? _progress;
    private long _recycleBytes;
    private long _recycleItems;
    private bool _includeRecycleBin;
    private string _largeFolder;
    private CancellationTokenSource? _largeScan;
    private bool _startupLoaded;

    private readonly ChangeLedger? _ledger;

    public MaintenanceViewModel(
        CleanupService cleanup,
        IRecycleBin recycleBin,
        IStartupManager startup,
        ISystemInfoProvider systemInfo,
        IElevationService elevation,
        IShellLauncher launcher,
        IConfirmationService confirm,
        IFileDialogService files,
        ISettingsService settings,
        IActivityLog activity,
        INotificationService notifications,
        TimeProvider time,
        ILogger<MaintenanceViewModel> logger,
        ChangeLedger? ledger = null)
    {
        _ledger = ledger;
        _cleanup = cleanup ?? throw new ArgumentNullException(nameof(cleanup));
        _recycleBin = recycleBin ?? throw new ArgumentNullException(nameof(recycleBin));
        _startup = startup ?? throw new ArgumentNullException(nameof(startup));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _largeFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var elevated = _elevation.IsElevated;
        foreach (var rule in _cleanup.Rules)
        {
            Categories.Add(new CleanupCategoryViewModel(rule, elevated || !rule.RequiresAdministrator, OnSelectionChanged));
        }

        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        CleanCommand = new AsyncRelayCommand(CleanAsync, () => !IsBusy && _hasScanned && SelectedBytes > 0);
        RefreshStartupCommand = new RelayCommand(LoadStartup);
        ChooseFolderCommand = new RelayCommand(ChooseFolder, () => _largeScan is null);
        ScanLargeCommand = new AsyncRelayCommand(ScanLargeAsync, () => _largeScan is null);
        CancelLargeCommand = new RelayCommand(() => _largeScan?.Cancel(), () => _largeScan is not null);
        SelectTabCommand = new RelayCommand<string>(t => SelectedTab = t ?? "cleanup");
        OpenStorageSettingsCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.StorageSettings).Message);
        OpenDiskCleanupCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.DiskCleanup).Message);
        OpenStartupSettingsCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.StartupAppsSettings).Message);
        OpenTaskManagerCommand = new RelayCommand(() => Message = _launcher.Launch(SystemTool.TaskManager).Message);
        RestartAsAdminCommand = new AsyncRelayCommand(RestartAsAdminAsync);
        SetReminderCommand = new AsyncRelayCommand<string>(SetReminderAsync);
    }

    public IReadOnlyList<HeroStat> HeroStats => _heroStats;

    public ObservableCollection<CleanupCategoryViewModel> Categories { get; } = [];

    public ObservableCollection<StartupItemViewModel> StartupItems { get; } = [];

    public ObservableCollection<LargeFileViewModel> LargeFiles { get; } = [];

    public ObservableCollection<DriveUsageViewModel> Drives { get; } = [];

    public IAsyncRelayCommand ScanCommand { get; }

    public IAsyncRelayCommand CleanCommand { get; }

    public IRelayCommand RefreshStartupCommand { get; }

    public IRelayCommand ChooseFolderCommand { get; }

    public IAsyncRelayCommand ScanLargeCommand { get; }

    public IRelayCommand CancelLargeCommand { get; }

    public IRelayCommand<string> SelectTabCommand { get; }

    public IRelayCommand OpenStorageSettingsCommand { get; }

    public IRelayCommand OpenDiskCleanupCommand { get; }

    public IRelayCommand OpenStartupSettingsCommand { get; }

    public IRelayCommand OpenTaskManagerCommand { get; }

    public IAsyncRelayCommand RestartAsAdminCommand { get; }

    public IAsyncRelayCommand<string> SetReminderCommand { get; }

    public bool IsElevated => _elevation.IsElevated;

    public string? CurrentSection => null;

    public void ShowSection(string sectionId) => SelectedTab = sectionId;

    public string SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value) && value == "startup" && !_startupLoaded)
            {
                LoadStartup();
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
                ScanCommand.NotifyCanExecuteChanged();
                CleanCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public string? Progress { get => _progress; private set => SetProperty(ref _progress, value); }

    public bool IncludeRecycleBin
    {
        get => _includeRecycleBin;
        set
        {
            if (SetProperty(ref _includeRecycleBin, value))
            {
                OnSelectionChanged();
            }
        }
    }

    public string RecycleBinText => _recycleItems == 0
        ? "Empty"
        : $"{ByteFormatter.Format(_recycleBytes)} · {Amount.Of(_recycleItems, "item")}";

    public bool HasRecycleItems => _recycleItems > 0;

    public long SelectedBytes => Categories.Where(c => c.IsSelected && c.IsAvailable).Sum(c => c.Bytes) + (_includeRecycleBin ? _recycleBytes : 0);

    public string SelectedText => _hasScanned ? $"{ByteFormatter.Format(SelectedBytes)} selected" : "Scan to see what can be cleaned";

    public string TotalText => ByteFormatter.Format(Categories.Where(c => c.IsAvailable).Sum(c => c.Bytes) + _recycleBytes);

    public string LargeFolder { get => _largeFolder; private set => SetProperty(ref _largeFolder, value); }

    public bool IsScanningLarge => _largeScan is not null;

    public int ReminderDays => _settings.Current.CleanupReminderDays;

    public void OnNavigatedTo()
    {
        LoadDrives();
        RefreshRecycleBin();
        if (!_hasScanned && !IsBusy)
        {
            _ = ScanAsync();
        }

        if (_selectedTab == "startup" && !_startupLoaded)
        {
            LoadStartup();
        }

        UpdateHero();
    }

    public void OnNavigatedFrom() => _largeScan?.Cancel();

    // ------------------------------------------------------------------ Cleanup

    internal async Task ScanAsync()
    {
        IsBusy = true;
        Message = null;
        try
        {
            var progress = new Progress<string>(p => Progress = p);
            var results = await _cleanup.ScanAsync(progress);
            foreach (var category in Categories)
            {
                category.Scan = category.CanRun ? results.FirstOrDefault(r => r.Rule.Id == category.Rule.Id) : null;
            }

            RefreshRecycleBin();
            _hasScanned = true;
        }
        catch (OperationCanceledException)
        {
            Message = "Scan cancelled.";
        }
        finally
        {
            Progress = null;
            IsBusy = false;
            OnSelectionChanged();
        }
    }

    internal async Task CleanAsync()
    {
        var chosen = Categories.Where(c => c.IsSelected && c.IsAvailable).ToList();
        if (chosen.Count == 0 && !(_includeRecycleBin && _recycleItems > 0))
        {
            return;
        }

        var text = new StringBuilder("These will be removed for good (they are caches and temporary files that rebuild themselves):\n\n");
        foreach (var category in chosen)
        {
            text.Append("• ").Append(category.Name).Append(" — ").Append(category.SizeText).Append('\n');
        }

        if (_includeRecycleBin && _recycleItems > 0)
        {
            text.Append("• Recycle Bin — ").Append(RecycleBinText).Append(" (cannot be restored afterwards)\n");
        }

        text.Append("\nFiles that are in use or changed since the scan are skipped.");
        if (!await _confirm.ConfirmAsync("Clean up now?", text.ToString(), "Clean up", isDestructive: true))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var progress = new Progress<string>(p => Progress = p);
            var report = await _cleanup.CleanAsync(chosen.Select(c => c.Scan!), progress);
            var freed = report.FreedBytes;
            var parts = new List<string>();

            if (_includeRecycleBin && _recycleItems > 0)
            {
                Progress = "Emptying the Recycle Bin…";
                var before = _recycleBytes;
                var emptied = _recycleBin.Empty();
                RefreshRecycleBin();
                if (emptied.Succeeded)
                {
                    freed += Math.Max(0, before - _recycleBytes);
                }
                else
                {
                    parts.Add(emptied.Message);
                }

                IncludeRecycleBin = false;
            }

            var summary = $"Freed {ByteFormatter.Format(freed)} ({Amount.Of(report.Deleted, "file")} removed"
                + (report.Skipped > 0 ? $", {report.Skipped.ToString("N0", CultureInfo.CurrentCulture)} in use and skipped)." : ").");
            parts.Insert(0, summary);
            Message = string.Join(" ", parts);
            _activity.Record(ActivitySeverity.Success, "Cleanup", Message);
            _notifications.Post(NotificationSeverity.Success, "Cleanup finished", summary);
            await SaveLastCleanupAsync();
        }
        catch (OperationCanceledException)
        {
            Message = "Cleanup cancelled.";
        }
        finally
        {
            Progress = null;
            IsBusy = false;
        }

        await ScanAsync();
        LoadDrives();
    }

    private void RefreshRecycleBin()
    {
        var info = _recycleBin.Query();
        _recycleBytes = info?.Bytes ?? 0;
        _recycleItems = info?.Items ?? 0;
        if (_recycleItems == 0)
        {
            _includeRecycleBin = false;
            OnPropertyChanged(nameof(IncludeRecycleBin));
        }

        OnPropertyChanged(nameof(RecycleBinText));
        OnPropertyChanged(nameof(HasRecycleItems));
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedText));
        OnPropertyChanged(nameof(TotalText));
        CleanCommand.NotifyCanExecuteChanged();
        UpdateHero();
    }

    private async Task SaveLastCleanupAsync()
    {
        var now = _time.GetUtcNow();
        try
        {
            await _settings.UpdateAsync(s => s.LastCleanup = now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not record the cleanup time");
        }
    }

    private async Task SetReminderAsync(string? days)
    {
        if (!int.TryParse(days, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            return;
        }

        try
        {
            await _settings.UpdateAsync(s => s.CleanupReminderDays = value);
            OnPropertyChanged(nameof(ReminderDays));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "The reminder setting could not be saved: " + PlainError.Explain(ex);
        }
    }

    // ------------------------------------------------------------------ Startup apps

    internal void LoadStartup()
    {
        _startupLoaded = true;
        StartupItems.Clear();
        var elevated = _elevation.IsElevated;
        foreach (var item in _startup.List())
        {
            StartupItems.Add(new StartupItemViewModel(item, elevated || !item.RequiresAdministrator, ToggleStartupAsync));
        }

        UpdateHero();
    }

    internal async Task ToggleStartupAsync(StartupItemViewModel item, bool enable)
    {
        if (!enable && !await _confirm.ConfirmAsync($"Stop {item.Name} starting with Windows?",
                "The app stays installed and you can still open it yourself. You can turn this back on here, in Task Manager or in Settings.", "Turn off"))
        {
            item.RefreshState();
            return;
        }

        var result = _startup.SetEnabled(item.Item, enable);
        Message = result.Message;
        if (result.Succeeded)
        {
            item.IsEnabled = enable;
            item.Item = item.Item with { IsEnabled = enable };
            _ledger?.NoteStartup(item.Item, enable);
            _activity.Record(ActivitySeverity.Success, $"Startup app {item.Name} turned {(enable ? "on" : "off")}");
        }
        else
        {
            item.RefreshState();
        }

        UpdateHero();
    }

    // ------------------------------------------------------------------ Large files

    private void ChooseFolder()
    {
        if (_files.PickFolder("Choose a folder to search for large files") is { } folder)
        {
            LargeFolder = folder;
        }
    }

    internal async Task ScanLargeAsync()
    {
        if (!Directory.Exists(LargeFolder))
        {
            Message = "That folder no longer exists.";
            return;
        }

        _largeScan = new CancellationTokenSource();
        RefreshLargeCommands();
        LargeFiles.Clear();
        try
        {
            var progress = new Progress<int>(count => Progress = $"Looked at {count.ToString("N0", CultureInfo.CurrentCulture)} files…");
            var files = await LargeFileScanner.ScanAsync(LargeFolder, scanned: progress, cancellationToken: _largeScan.Token);
            foreach (var file in files)
            {
                LargeFileViewModel? row = null;
                row = new LargeFileViewModel(
                    file,
                    new RelayCommand(() => Message = _launcher.OpenFolder(file.Folder).Message),
                    new AsyncRelayCommand(() => RecycleAsync(row!)));
                LargeFiles.Add(row);
            }

            Message = files.Count == 0 ? "No files of 100 MB or more in that folder." : $"Found {Amount.Of(files.Count, "large file")}.";
        }
        catch (OperationCanceledException)
        {
            Message = "Search cancelled.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "The folder could not be searched: " + PlainError.Explain(ex);
        }
        finally
        {
            Progress = null;
            _largeScan?.Dispose();
            _largeScan = null;
            RefreshLargeCommands();
        }
    }

    private async Task RecycleAsync(LargeFileViewModel row)
    {
        if (!await _confirm.ConfirmAsync("Move to the Recycle Bin?", $"{row.Name} ({row.SizeText})\n{row.Folder}\n\nYou can restore it from the Recycle Bin until it is emptied.", "Move to Recycle Bin", isDestructive: true))
        {
            return;
        }

        var result = _recycleBin.MoveToRecycleBin(row.File.Path);
        Message = result.Message;
        if (result.Succeeded)
        {
            LargeFiles.Remove(row);
            _activity.Record(ActivitySeverity.Info, $"Moved {row.Name} to the Recycle Bin");
            RefreshRecycleBin();
            LoadDrives();
        }
    }

    private void RefreshLargeCommands()
    {
        OnPropertyChanged(nameof(IsScanningLarge));
        ScanLargeCommand.NotifyCanExecuteChanged();
        CancelLargeCommand.NotifyCanExecuteChanged();
        ChooseFolderCommand.NotifyCanExecuteChanged();
    }

    // ------------------------------------------------------------------ Storage

    private void LoadDrives()
    {
        Drives.Clear();
        try
        {
            foreach (var drive in _systemInfo.GetFixedDrives())
            {
                Drives.Add(new DriveUsageViewModel(drive));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read drives");
        }

        UpdateHero();
    }

    private async Task RestartAsAdminAsync()
    {
        if (await _confirm.ConfirmAsync("Restart avgstef as administrator?", "Windows will ask for permission. Cleaning the Windows Temp folder and changing startup apps for all users need administrator rights.", "Restart"))
        {
            var result = _elevation.RestartElevated();
            if (!result.Succeeded)
            {
                Message = result.Message;
            }
        }
    }

    private void UpdateHero()
    {
        var culture = CultureInfo.CurrentCulture;
        _heroStats[0].Value = _hasScanned ? TotalText : "—";
        _heroStats[1].Value = _startupLoaded ? StartupItems.Count(s => s.IsEnabled).ToString(culture) : "—";
        var system = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";
        var drive = Drives.FirstOrDefault(d => d.RootPath.StartsWith(system, StringComparison.OrdinalIgnoreCase)) ?? Drives.FirstOrDefault();
        _heroStats[2].Value = drive?.FreeText ?? "—";
        _heroStats[3].Value = _settings.Current.LastCleanup is { } last ? last.ToLocalTime().ToString("d", culture) : "Never";
    }
}
