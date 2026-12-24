using System.Globalization;
using System.IO;
using System.Windows.Media;
using avgstef.App.Services;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

/// <summary>A selectable swatch or tile in the personalization gallery (look preset, accent or surface).</summary>
public sealed class AppearanceChoice : ObservableObject
{
    private bool _isSelected;

    public AppearanceChoice(object value, string name, string description, string primary, string secondary, string surface, Action<AppearanceChoice> select)
    {
        Value = value;
        Name = name;
        Description = description;
        PrimaryColor = primary;
        SecondaryColor = secondary;
        SurfaceColor = surface;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public object Value { get; }

    public string Name { get; }

    public string Description { get; }

    /// <summary>Colours as #RRGGBB / #AARRGGBB strings; WPF converts them to brushes in bindings.</summary>
    public string PrimaryColor { get; }

    public string SecondaryColor { get; }

    public string SurfaceColor { get; }

    public IRelayCommand SelectCommand { get; }

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>
/// Editable copy of the user's settings. Appearance ("Personalize avgstef") previews live and is saved automatically;
/// the other settings are applied when the user presses Save, and Revert discards those edits.
/// Settings that belong to later phases are listed as planned instead of being shown as inactive controls.
/// </summary>
public sealed class SettingsViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
{
    private AppSettings? _opened;
    private CancellationTokenSource? _pendingSave;
    private string _saveStatus = string.Empty;
    private static readonly TimeSpan AppearanceSaveDelay = TimeSpan.FromMilliseconds(350);

    private readonly IAppearancePreview? _preview;
    private AppSettings _look = new();
    private CancellationTokenSource? _pendingAppearanceSave;
    private string _customAccentText = string.Empty;
    private readonly HeroStat[] _heroStats =
    [
        new("Look", "—", "Icon.Brush"),
        new("Accent", "—", "Icon.Sparkle"),
        new("Scale", "—", "Icon.Monitor") { ShowRing = false },
        new("Motion", "—", "Icon.Pulse"),
    ];

    private readonly ISettingsService _settings;
    private readonly IAppPaths _paths;
    private readonly IShellLauncher _launcher;
    private readonly INotificationService _notifications;
    private readonly IActivityLog _activity;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly AppUpdateService? _updates;
    private readonly ProblemReportService? _reports;

    private AppSettings _saved;
    private int _refreshSeconds;
    private DiagnosticLevel _minimumLogLevel;
    private bool _showInformationalNotifications;
    private int _logRetentionDays;
    private bool _downloadAppIcons;
    private bool _showGameFootage = true;
    private bool _checkForNewVersion = true;
    private bool _checkAppUpdates = true;
    private string? _versionNote;
    private string? _reportNote;
    private bool _alertsEnabled;
    private int _cpuAlertPercent;
    private int _memoryAlertPercent;
    private int _lowDiskAlertPercent;
    private int _heatAlertCelsius;
    private bool _createRestorePoint;
    private bool _startWithWindows;
    private bool _startMinimized;
    private bool _isSaving;

    public SettingsViewModel(
        ISettingsService settings,
        IAppPaths paths,
        IShellLauncher launcher,
        INotificationService notifications,
        IActivityLog activity,
        ILogger<SettingsViewModel> logger,
        ElevatedStartViewModel afterRestart,
        IAppearancePreview? preview = null,
        AppUpdateService? updates = null,
        ProblemReportService? reports = null)
    {
        _updates = updates;
        _reports = reports;
        CheckVersionCommand = new AsyncRelayCommand(CheckVersionAsync, () => _updates is not null);
        OpenVersionCommand = new RelayCommand(() => _updates?.OpenPage());
        ReportCommand = new AsyncRelayCommand(WriteReportAsync, () => _reports is not null);
        if (_updates is not null)
        {
            _updates.Changed += (_, _) => ShowVersion();
        }

        AfterRestart = afterRestart ?? throw new ArgumentNullException(nameof(afterRestart));
        _preview = preview;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => IsDirty && !IsSaving);
        RevertCommand = new RelayCommand(Revert, () => IsDirty && !IsSaving);
        RestoreDefaultsCommand = new RelayCommand(RestoreDefaults, () => !IsSaving);
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => CanUndo && !IsSaving);
        OpenConfigurationFolderCommand = new RelayCommand(() => OpenFolder(_paths.ConfigurationDirectory));
        OpenLogFolderCommand = new RelayCommand(() => OpenFolder(_paths.LogDirectory));
        OpenDataFolderCommand = new RelayCommand(() => OpenFolder(_paths.ApplicationDataDirectory));


        Presets = AppearancePresets.All
            .Select(p => new AppearanceChoice(p, p.Name, p.Description, Hex(AccentOf(p.Accent).Primary), Hex(AccentOf(p.Accent).Secondary), SurfaceSwatch(p.Surface), ApplyPreset))
            .ToList();
        AccentChoices = ThemeService.Accents
            .Select(a => new AppearanceChoice(a.Key, a.Value.Name, string.Empty, Hex(a.Value.Primary), Hex(a.Value.Secondary), string.Empty, c => Accent = (AccentTheme)c.Value))
            .ToList();
        SurfaceChoices =
        [
            new(SurfaceStyle.Midnight, "Midnight", "Deep navy, the default", "#FF0D111E", "#FF1F2640", "#FF060812", c => Surface = (SurfaceStyle)c.Value),
            new(SurfaceStyle.Graphite, "Graphite", "Neutral dark grey", "#FF131417", "#FF2A2C33", "#FF0B0C0E", c => Surface = (SurfaceStyle)c.Value),
            new(SurfaceStyle.Oled, "OLED black", "True black, saves power on OLED", "#FF08090B", "#FF1C1E24", "#FF000000", c => Surface = (SurfaceStyle)c.Value),
            new(SurfaceStyle.Aurora, "Aurora", "Purple night sky with stronger glows", "#FF100D24", "#FF282150", "#FF080617", c => Surface = (SurfaceStyle)c.Value),
        ];
        ApplyCustomAccentCommand = new RelayCommand(ApplyCustomAccent);
        ResetAppearanceCommand = new RelayCommand(ResetAppearance);

        _saved = _settings.Current;
        LoadFrom(_saved);
    }

    // ------------------------------------------------------------------ Personalization (live)

    public IReadOnlyList<AppearanceChoice> Presets { get; }

    public IReadOnlyList<AppearanceChoice> AccentChoices { get; }

    public IReadOnlyList<AppearanceChoice> SurfaceChoices { get; }

    public IReadOnlyList<HeroStat> HeroStats => _heroStats;

    public IRelayCommand ApplyCustomAccentCommand { get; }

    public IRelayCommand ResetAppearanceCommand { get; }

    public AccentTheme Accent
    {
        get => _look.Accent;
        set => EditLook(_look.Accent != value, () => _look.Accent = value);
    }

    public bool IsCustomAccent => _look.Accent == AccentTheme.Custom;

    /// <summary>The custom accent text box; applied with <see cref="ApplyCustomAccentCommand"/> or as soon as it is a valid colour.</summary>
    public string CustomAccentText
    {
        get => _customAccentText;
        set
        {
            if (SetProperty(ref _customAccentText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(IsCustomAccentTextValid));
                if (IsCustomAccentTextValid)
                {
                    ApplyCustomAccent();
                }
            }
        }
    }

    public bool IsCustomAccentTextValid => AppSettingsValidator.IsHexColor(NormalizeHex(_customAccentText));

    public string CustomAccentPreview => _look.CustomAccentColor;

    public SurfaceStyle Surface
    {
        get => _look.Surface;
        set => EditLook(_look.Surface != value, () => _look.Surface = value);
    }

    public GlowLevel Glow
    {
        get => _look.Glow;
        set => EditLook(_look.Glow != value, () => _look.Glow = value);
    }

    public CornerStyle Corners
    {
        get => _look.Corners;
        set => EditLook(_look.Corners != value, () => _look.Corners = value);
    }

    public int InterfaceScale
    {
        get => _look.InterfaceScale;
        set
        {
            var clamped = Math.Clamp(value, AppSettingsValidator.MinScale, AppSettingsValidator.MaxScale);
            EditLook(_look.InterfaceScale != clamped, () => _look.InterfaceScale = clamped);
        }
    }

    public AnimationSpeed AnimationSpeed
    {
        get => _look.AnimationSpeed;
        set => EditLook(_look.AnimationSpeed != value, () => _look.AnimationSpeed = value);
    }

    public DockPosition DockPosition
    {
        get => _look.DockPosition;
        set => EditLook(_look.DockPosition != value, () => _look.DockPosition = value);
    }

    /// <summary>How much of the wallpaper shows through the window.</summary>
    public int Transparency
    {
        get => _look.Transparency;
        set => EditLook(_look.Transparency != value, () => _look.Transparency = value);
    }

    public int Scrolling
    {
        get => _look.Scrolling;
        set => EditLook(_look.Scrolling != value, () => _look.Scrolling = value);
    }

    public BackgroundPattern BackgroundPattern
    {
        get => _look.BackgroundPattern;
        set => EditLook(_look.BackgroundPattern != value, () => _look.BackgroundPattern = value);
    }

    public UiFont Font
    {
        get => _look.Font;
        set => EditLook(_look.Font != value, () => _look.Font = value);
    }

    public bool IsSanFranciscoInstalled => ThemeService.IsSanFranciscoInstalled;

    public string FontNote => IsSanFranciscoInstalled
        ? "Auto uses Segoe UI, the Windows system font. SF Pro is installed on this PC, so San Francisco works too."
        : "Auto uses Segoe UI, the Windows system font. SF Pro is not installed on this PC, so San Francisco falls back to Segoe UI; Apple's licence doesn't allow avgstef to include it.";

    public bool ShowHubConnectors
    {
        get => _look.ShowHubConnectors;
        set => EditLook(_look.ShowHubConnectors != value, () => _look.ShowHubConnectors = value);
    }

    public bool EnableAnimations
    {
        get => _look.EnableAnimations;
        set => EditLook(_look.EnableAnimations != value, () => _look.EnableAnimations = value);
    }

    /// <summary>Name used in greetings. Empty uses the PC name.</summary>
    public string DisplayName
    {
        get => _look.DisplayName;
        set
        {
            var cleaned = new string((value ?? string.Empty).Where(c => !char.IsControl(c)).ToArray());
            if (cleaned.Length > AppSettingsValidator.MaxDisplayNameLength)
            {
                cleaned = cleaned[..AppSettingsValidator.MaxDisplayNameLength];
            }

            EditLook(!string.Equals(_look.DisplayName, cleaned, StringComparison.Ordinal), () => _look.DisplayName = cleaned);
        }
    }

    public string ActivePresetName => AppearancePresets.All.FirstOrDefault(p => p.Matches(_look))?.Name ?? "Custom mix";

    public string AppearanceStatus { get; private set; } = "Every change works at once and is saved.";

    /// <summary>Saves pending appearance changes now instead of after the short delay. Used when leaving the page and by tests.</summary>
    internal async Task FlushAppearanceAsync()
    {
        _pendingAppearanceSave?.Cancel();
        _pendingAppearanceSave = null;
        await SaveAppearanceAsync().ConfigureAwait(true);
    }

    private void EditLook(bool changed, Action apply)
    {
        if (!changed)
        {
            return;
        }

        apply();
        AfterLookChanged();
        ScheduleAppearanceSave();
    }

    private void AfterLookChanged()
    {
        OnPropertyChanged(nameof(Accent));
        OnPropertyChanged(nameof(IsCustomAccent));
        OnPropertyChanged(nameof(CustomAccentPreview));
        OnPropertyChanged(nameof(Surface));
        OnPropertyChanged(nameof(Glow));
        OnPropertyChanged(nameof(Transparency));
        OnPropertyChanged(nameof(Scrolling));
        OnPropertyChanged(nameof(Corners));
        OnPropertyChanged(nameof(InterfaceScale));
        OnPropertyChanged(nameof(AnimationSpeed));
        OnPropertyChanged(nameof(DockPosition));
        OnPropertyChanged(nameof(BackgroundPattern));
        OnPropertyChanged(nameof(ShowHubConnectors));
        OnPropertyChanged(nameof(Font));
        OnPropertyChanged(nameof(EnableAnimations));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(ActivePresetName));

        foreach (var preset in Presets)
        {
            preset.IsSelected = ((AppearancePreset)preset.Value).Matches(_look);
        }

        foreach (var accent in AccentChoices)
        {
            accent.IsSelected = Equals(accent.Value, _look.Accent);
        }

        foreach (var surface in SurfaceChoices)
        {
            surface.IsSelected = Equals(surface.Value, _look.Surface);
        }

        _heroStats[0].Value = ActivePresetName;
        _heroStats[1].Value = ThemeService.AccentName(_look);
        _heroStats[2].Value = string.Create(CultureInfo.CurrentCulture, $"{_look.InterfaceScale}%");
        _heroStats[3].Value = _look.EnableAnimations ? _look.AnimationSpeed.ToString() : "Off";

        try
        {
            _preview?.Preview(BuildSettings());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _logger.LogWarning(ex, "Previewing appearance failed");
        }
    }

    private void ScheduleAppearanceSave()
    {
        _pendingAppearanceSave?.Cancel();
        var cts = new CancellationTokenSource();
        _pendingAppearanceSave = cts;
        _ = SaveAppearanceLaterAsync(cts.Token);
    }

    private async Task SaveAppearanceLaterAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(AppearanceSaveDelay, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await SaveAppearanceAsync().ConfigureAwait(true);
    }

    private async Task SaveAppearanceAsync()
    {
        // Save the stored settings with only the look replaced, so unsaved edits elsewhere on the page stay unsaved.
        var current = _settings.Current;
        if (current.HasSameAppearance(_look))
        {
            return;
        }

        var look = _look;
        try
        {
            await _settings.UpdateAsync(s => s.CopyAppearanceFrom(look)).ConfigureAwait(true);
            var saved = _saved.Clone();
            saved.CopyAppearanceFrom(_settings.Current);
            _saved = saved;
            SetAppearanceStatus("Saved. It works already.");
            SaveStatus = "Saved. It works already.";
            ShowUndo();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Saving appearance failed");
            SetAppearanceStatus("Your look could not be saved: " + PlainError.Explain(ex));
            _notifications.Post(NotificationSeverity.Error, "Appearance was not saved", PlainError.Explain(ex));
        }

        OnPropertyChanged(nameof(IsDirty));
        RefreshCommandStates();
    }

    private void SetAppearanceStatus(string text)
    {
        AppearanceStatus = text;
        OnPropertyChanged(nameof(AppearanceStatus));
    }

    private void ApplyPreset(AppearanceChoice choice)
    {
        var preset = (AppearancePreset)choice.Value;
        EditLook(!preset.Matches(_look), () => preset.ApplyTo(_look));
    }

    private void ApplyCustomAccent()
    {
        var hex = NormalizeHex(_customAccentText);
        if (!AppSettingsValidator.IsHexColor(hex))
        {
            SetAppearanceStatus("Enter a colour like #FF7A1A.");
            return;
        }

        EditLook(
            _look.Accent != AccentTheme.Custom || !string.Equals(_look.CustomAccentColor, hex, StringComparison.OrdinalIgnoreCase),
            () =>
            {
                _look.Accent = AccentTheme.Custom;
                _look.CustomAccentColor = hex!;
            });
    }

    private void ResetAppearance()
    {
        var defaults = new AppSettings();
        EditLook(!_look.HasSameAppearance(defaults), () => _look.CopyAppearanceFrom(defaults));
    }

    private static string? NormalizeHex(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 6)
        {
            t = "#" + t;
        }

        return t.ToUpperInvariant();
    }

    private static (Color Primary, Color Secondary) AccentOf(AccentTheme accent)
        => ThemeService.ResolveAccent(new AppSettings { Accent = accent });

    private static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static string SurfaceSwatch(SurfaceStyle surface) => surface switch
    {
        SurfaceStyle.Graphite => "#FF131417",
        SurfaceStyle.Oled => "#FF000000",
        SurfaceStyle.Aurora => "#FF171333",
        _ => "#FF0D111E",
    };

    public IAsyncRelayCommand SaveCommand { get; }

    public IRelayCommand RevertCommand { get; }

    public IRelayCommand RestoreDefaultsCommand { get; }

    /// <summary>Back to how everything on this page was when it was opened.</summary>
    public IAsyncRelayCommand UndoCommand { get; }

    /// <summary>Something was changed since the page was opened.</summary>
    public bool CanUndo => _opened is { } before && !SameSettings(before, _settings.Current);

    public string SaveStatus { get => _saveStatus; private set => SetProperty(ref _saveStatus, value); }

    public IRelayCommand OpenConfigurationFolderCommand { get; }

    public IRelayCommand OpenLogFolderCommand { get; }

    public IRelayCommand OpenDataFolderCommand { get; }

    public int RefreshSeconds
    {
        get => _refreshSeconds;
        set => Edit(ref _refreshSeconds, value);
    }

    public DiagnosticLevel MinimumLogLevel
    {
        get => _minimumLogLevel;
        set => Edit(ref _minimumLogLevel, value);
    }

    public bool ShowInformationalNotifications
    {
        get => _showInformationalNotifications;
        set => Edit(ref _showInformationalNotifications, value);
    }

    public int LogRetentionDays
    {
        get => _logRetentionDays;
        set => Edit(ref _logRetentionDays, value);
    }

    public bool AlertsEnabled
    {
        get => _alertsEnabled;
        set => Edit(ref _alertsEnabled, value);
    }

    public int CpuAlertPercent
    {
        get => _cpuAlertPercent;
        set => Edit(ref _cpuAlertPercent, value);
    }

    public int MemoryAlertPercent
    {
        get => _memoryAlertPercent;
        set => Edit(ref _memoryAlertPercent, value);
    }

    public int HeatAlertCelsius
    {
        get => _heatAlertCelsius;
        set => Edit(ref _heatAlertCelsius, value);
    }

    public int LowDiskAlertPercent
    {
        get => _lowDiskAlertPercent;
        set => Edit(ref _lowDiskAlertPercent, value);
    }

    public bool DownloadAppIcons
    {
        get => _downloadAppIcons;
        set => Edit(ref _downloadAppIcons, value);
    }

    public bool CheckForNewVersion
    {
        get => _checkForNewVersion;
        set => Edit(ref _checkForNewVersion, value);
    }

    /// <summary>Whether avgstef looks for updates of your apps by itself; how often is chosen on the Updates page.</summary>
    public bool CheckAppUpdates
    {
        get => _checkAppUpdates;
        set => Edit(ref _checkAppUpdates, value);
    }

    public bool ShowGameFootage
    {
        get => _showGameFootage;
        set => Edit(ref _showGameFootage, value);
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => Edit(ref _startWithWindows, value);
    }

    public bool StartMinimized
    {
        get => _startMinimized;
        set => Edit(ref _startMinimized, value);
    }

    public bool CreateRestorePointBeforeChanges
    {
        get => _createRestorePoint;
        set => Edit(ref _createRestorePoint, value);
    }

    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value))
            {
                RefreshCommandStates();
            }
        }
    }

    /// <summary>True when settings other than the look (which saves itself) have unsaved edits.</summary>
    public bool IsDirty
    {
        get
        {
            var form = BuildSettings();
            return form.MonitoringRefreshSeconds != _saved.MonitoringRefreshSeconds
                || form.MinimumLogLevel != _saved.MinimumLogLevel
                || form.ShowInformationalNotifications != _saved.ShowInformationalNotifications
                || form.LogRetentionDays != _saved.LogRetentionDays
                || form.DownloadAppIcons != _saved.DownloadAppIcons
                || form.ShowGameFootage != _saved.ShowGameFootage
                || form.CheckForNewVersion != _saved.CheckForNewVersion
                || form.UpdateCheckIntervalHours != _saved.UpdateCheckIntervalHours
                || form.CreateRestorePointBeforeChanges != _saved.CreateRestorePointBeforeChanges
                || form.StartWithWindows != _saved.StartWithWindows
                || form.StartMinimized != _saved.StartMinimized
                || form.AlertsEnabled != _saved.AlertsEnabled
                || form.CpuAlertPercent != _saved.CpuAlertPercent
                || form.MemoryAlertPercent != _saved.MemoryAlertPercent
                || form.LowDiskAlertPercent != _saved.LowDiskAlertPercent
                || form.HeatAlertCelsius != _saved.HeatAlertCelsius;
        }
    }

    public string Version => AppInfo.Version;

    public string Runtime => AppInfo.RuntimeDescription;

    public string ConfigurationDirectory => _paths.ConfigurationDirectory;

    public string ApplicationDataDirectory => _paths.ApplicationDataDirectory;

    public string LogDirectory => _paths.LogDirectory;

    public IAsyncRelayCommand CheckVersionCommand { get; }

    public IRelayCommand OpenVersionCommand { get; }

    public IAsyncRelayCommand ReportCommand { get; }

    public bool HasNewVersion => _updates?.Available is not null;

    /// <summary>What the last look for a new version said, or null.</summary>
    public string? VersionNote { get => _versionNote; private set => SetProperty(ref _versionNote, value); }

    public string? ReportNote { get => _reportNote; private set => SetProperty(ref _reportNote, value); }

    private async Task CheckVersionAsync()
    {
        VersionNote = "Asking GitHub";
        VersionNote = (await _updates!.CheckAsync()).Message;
    }

    private void ShowVersion()
    {
        VersionNote = _updates?.Available is { } release ? $"{release.Name} is out." : VersionNote;
        OnPropertyChanged(nameof(HasNewVersion));
    }

    private async Task WriteReportAsync()
    {
        var result = await _reports!.WriteAsync();
        ReportNote = result.Succeeded
            ? $"Saved as “{Path.GetFileName(result.Message)}”. Nothing was sent. Read it, then share it with the person who helps you."
            : result.Message;
        if (result.Succeeded)
        {
            OpenFolder(_reports.Folder);
        }
    }

    /// <summary>Whether fans and clocks come back after a restart of Windows.</summary>
    public ElevatedStartViewModel AfterRestart { get; }

    public string SettingsFilePath => _settings.SettingsFilePath;

    public void OnNavigatedTo()
    {
        _opened = _settings.Current;
        ShowUndo();
        _ = AfterRestart.RefreshAsync();
        if (!IsDirty)
        {
            _saved = _settings.Current;
            LoadFrom(_saved);
        }
    }

    public void OnNavigatedFrom()
    {
        if (_pendingAppearanceSave is not null)
        {
            _ = FlushAppearanceAsync();
        }

        if (_pendingSave is not null)
        {
            _ = SaveNowAsync();
        }
    }

    /// <summary>State such as the last update check changes by itself and is nothing to undo.</summary>
    private static bool SameSettings(AppSettings a, AppSettings b)
        => a.HasSameAppearance(b) && a.AlertsEnabled == b.AlertsEnabled && a.CpuAlertPercent == b.CpuAlertPercent
            && a.MemoryAlertPercent == b.MemoryAlertPercent && a.LowDiskAlertPercent == b.LowDiskAlertPercent && a.HeatAlertCelsius == b.HeatAlertCelsius
            && a.MonitoringRefreshSeconds == b.MonitoringRefreshSeconds && a.MinimumLogLevel == b.MinimumLogLevel
            && a.ShowInformationalNotifications == b.ShowInformationalNotifications && a.LogRetentionDays == b.LogRetentionDays
            && a.DownloadAppIcons == b.DownloadAppIcons && a.ShowGameFootage == b.ShowGameFootage
            && a.CheckForNewVersion == b.CheckForNewVersion && (a.UpdateCheckIntervalHours > 0) == (b.UpdateCheckIntervalHours > 0)
            && a.CreateRestorePointBeforeChanges == b.CreateRestorePointBeforeChanges && a.StartWithWindows == b.StartWithWindows
            && a.StartMinimized == b.StartMinimized;

    private void ShowUndo()
    {
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
    }

    private async Task UndoAsync()
    {
        if (_opened is not { } before)
        {
            return;
        }

        _pendingSave?.Cancel();
        _pendingSave = null;
        LoadFrom(before);
        await SaveAsync();
        SaveStatus = "Your earlier settings are back.";
    }

    /// <summary>Saves a moment after the last change, so moving a slider writes the file once.</summary>
    private async Task SaveSoonAsync()
    {
        _pendingSave?.Cancel();
        var pending = _pendingSave = new CancellationTokenSource();
        try
        {
            await Task.Delay(AppearanceSaveDelay, pending.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await SaveNowAsync();
    }

    private async Task SaveNowAsync()
    {
        _pendingSave?.Cancel();
        _pendingSave = null;
        if (IsDirty)
        {
            await SaveAsync();
        }
    }


    internal AppSettings BuildSettings()
    {
        // Start from what is stored now, so values other pages saved meanwhile (pinned apps, schedules) are kept.
        var settings = _settings.Current.Clone();
        WriteForm(settings);
        return settings;
    }

    private void WriteForm(AppSettings settings)
    {
        settings.CopyAppearanceFrom(_look);
        settings.AlertsEnabled = AlertsEnabled;
        settings.CpuAlertPercent = CpuAlertPercent;
        settings.MemoryAlertPercent = MemoryAlertPercent;
        settings.LowDiskAlertPercent = LowDiskAlertPercent;
        settings.HeatAlertCelsius = HeatAlertCelsius;
        settings.MonitoringRefreshSeconds = RefreshSeconds;
        settings.MinimumLogLevel = MinimumLogLevel;
        settings.ShowInformationalNotifications = ShowInformationalNotifications;
        settings.LogRetentionDays = LogRetentionDays;
        settings.DownloadAppIcons = DownloadAppIcons;
        settings.ShowGameFootage = ShowGameFootage;
        settings.CheckForNewVersion = CheckForNewVersion;
        if (CheckAppUpdates != settings.UpdateCheckIntervalHours > 0)
        {
            settings.UpdateCheckIntervalHours = CheckAppUpdates ? new AppSettings().UpdateCheckIntervalHours : 0;
        }

        settings.CreateRestorePointBeforeChanges = CreateRestorePointBeforeChanges;
        settings.StartWithWindows = StartWithWindows;
        settings.StartMinimized = StartMinimized;
    }

    private async Task SaveAsync()
    {
        IsSaving = true;
        _pendingAppearanceSave?.Cancel();
        _pendingAppearanceSave = null;
        try
        {
            await _settings.UpdateAsync(WriteForm);
            _saved = _settings.Current;
            LoadFrom(_saved);
            _activity.Record(ActivitySeverity.Success, "Settings saved");
            SaveStatus = "Saved. It works already.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Saving settings failed");
            _activity.Record(ActivitySeverity.Error, "Settings were not saved", PlainError.Explain(ex));
            _notifications.Post(NotificationSeverity.Error, "Settings were not saved", PlainError.Explain(ex));
        }
        finally
        {
            IsSaving = false;
            ShowUndo();
        }
    }

    /// <summary>Discards unsaved non-appearance edits. The look is already saved, so it is kept.</summary>
    private void Revert()
    {
        var keep = _saved.Clone();
        keep.CopyAppearanceFrom(_look);
        LoadFrom(keep);
    }

    private void RestoreDefaults()
    {
        // Works at once like every other change here, and Undo brings the old values back.
        var defaults = new AppSettings();
        RefreshSeconds = defaults.MonitoringRefreshSeconds;
        MinimumLogLevel = defaults.MinimumLogLevel;
        ShowInformationalNotifications = defaults.ShowInformationalNotifications;
        LogRetentionDays = defaults.LogRetentionDays;
        DownloadAppIcons = defaults.DownloadAppIcons;
        ShowGameFootage = defaults.ShowGameFootage;
        CheckForNewVersion = defaults.CheckForNewVersion;
        CheckAppUpdates = defaults.UpdateCheckIntervalHours > 0;
        AlertsEnabled = defaults.AlertsEnabled;
        CpuAlertPercent = defaults.CpuAlertPercent;
        MemoryAlertPercent = defaults.MemoryAlertPercent;
        LowDiskAlertPercent = defaults.LowDiskAlertPercent;
        HeatAlertCelsius = defaults.HeatAlertCelsius;
        CreateRestorePointBeforeChanges = defaults.CreateRestorePointBeforeChanges;
        StartWithWindows = defaults.StartWithWindows;
        StartMinimized = defaults.StartMinimized;
    }

    private void OpenFolder(string path)
    {
        OperationResult result;
        try
        {
            Directory.CreateDirectory(path);
            result = _launcher.OpenFolder(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = OperationResult.Failure(PlainError.Explain(ex), ex);
        }

        if (!result.Succeeded)
        {
            _notifications.Post(NotificationSeverity.Error, "Could not open the folder", result.Message);
        }
    }

    private void LoadFrom(AppSettings settings)
    {
        _look = settings.Clone();
        _customAccentText = settings.CustomAccentColor;
        OnPropertyChanged(nameof(CustomAccentText));
        OnPropertyChanged(nameof(IsCustomAccentTextValid));
        _refreshSeconds = settings.MonitoringRefreshSeconds;
        _minimumLogLevel = settings.MinimumLogLevel;
        _showInformationalNotifications = settings.ShowInformationalNotifications;
        _logRetentionDays = settings.LogRetentionDays;
        _downloadAppIcons = settings.DownloadAppIcons;
        _showGameFootage = settings.ShowGameFootage;
        _checkForNewVersion = settings.CheckForNewVersion;
        _checkAppUpdates = settings.UpdateCheckIntervalHours > 0;
        _alertsEnabled = settings.AlertsEnabled;
        _cpuAlertPercent = settings.CpuAlertPercent;
        _memoryAlertPercent = settings.MemoryAlertPercent;
        _lowDiskAlertPercent = settings.LowDiskAlertPercent;
        _heatAlertCelsius = settings.HeatAlertCelsius;
        _createRestorePoint = settings.CreateRestorePointBeforeChanges;
        _startWithWindows = settings.StartWithWindows;
        _startMinimized = settings.StartMinimized;

        AfterLookChanged();
        OnPropertyChanged(nameof(RefreshSeconds));
        OnPropertyChanged(nameof(MinimumLogLevel));
        OnPropertyChanged(nameof(ShowInformationalNotifications));
        OnPropertyChanged(nameof(LogRetentionDays));
        OnPropertyChanged(nameof(DownloadAppIcons));
        OnPropertyChanged(nameof(ShowGameFootage));
        OnPropertyChanged(nameof(CheckForNewVersion));
        OnPropertyChanged(nameof(CheckAppUpdates));
        OnPropertyChanged(nameof(AlertsEnabled));
        OnPropertyChanged(nameof(CpuAlertPercent));
        OnPropertyChanged(nameof(MemoryAlertPercent));
        OnPropertyChanged(nameof(LowDiskAlertPercent));
        OnPropertyChanged(nameof(HeatAlertCelsius));
        OnPropertyChanged(nameof(CreateRestorePointBeforeChanges));
        OnPropertyChanged(nameof(StartWithWindows));
        OnPropertyChanged(nameof(StartMinimized));
        OnPropertyChanged(nameof(IsDirty));
        RefreshCommandStates();
    }

    private void Edit<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (SetProperty(ref field, value, propertyName))
        {
            OnPropertyChanged(nameof(IsDirty));
            RefreshCommandStates();
            _ = SaveSoonAsync();
        }
    }

    private void RefreshCommandStates()
    {
        SaveCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
        RestoreDefaultsCommand.NotifyCanExecuteChanged();
    }
}
