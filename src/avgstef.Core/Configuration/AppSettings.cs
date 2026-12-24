namespace avgstef.Core.Configuration;

public enum AccentTheme
{
    Orange,
    Cyan,
    Violet,
    Magenta,
    Lime,
    Gold,
    Ruby,
    Ice,
    Custom,
}

/// <summary>The base colours of backgrounds and surfaces.</summary>
public enum SurfaceStyle
{
    Midnight,
    Graphite,
    Oled,
    Aurora,
}

public enum GlowLevel
{
    Off,
    Soft,
    Normal,
    Vivid,
}

public enum CornerStyle
{
    Sharp,
    Rounded,
    Soft,
}

public enum AnimationSpeed
{
    Relaxed,
    Normal,
    Snappy,
}

public enum DockPosition
{
    Bottom,
    Left,
}

/// <summary>The interface typeface. Auto uses Segoe UI, the Windows system font.</summary>
public enum UiFont
{
    Auto,
    SanFrancisco,
    Segoe,
}

public enum BackgroundPattern
{
    None,
    Dots,
    Grid,
}

/// <summary>Minimum severity written to the diagnostic log.</summary>
public enum DiagnosticLevel
{
    Debug,
    Information,
    Warning,
    Error,
}

/// <summary>
/// User preferences persisted to <c>%LOCALAPPDATA%\avgstef\settings.json</c>.
/// Every property must have a safe default so a missing or partial file still works.
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// 1 → 2: default accent briefly changed to cyan (files moved to cyan once).
    /// 2 → 3: neon orange is the default again; files from schema 1–2 are moved to orange once.
    /// 3 → 4: the calm look (neutral greys, no glow, system font) becomes the default; older files are moved to it once.
    /// </summary>
    public const int CurrentSchemaVersion = 5;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public AccentTheme Accent { get; set; } = AccentTheme.Orange;

    public bool EnableAnimations { get; set; } = true;

    /// <summary>How often live hardware readings refresh, in seconds.</summary>
    public int MonitoringRefreshSeconds { get; set; } = 2;

    public DiagnosticLevel MinimumLogLevel { get; set; } = DiagnosticLevel.Information;

    /// <summary>When false, informational and success notifications are suppressed. Warnings and errors are always shown.</summary>
    public bool ShowInformationalNotifications { get; set; } = true;

    /// <summary>Log files older than this many days are deleted at startup.</summary>
    public int LogRetentionDays { get; set; } = 14;

    /// <summary>Download catalog app icons from each publisher's official website (cached locally).</summary>
    public bool DownloadAppIcons { get; set; } = true;

    /// <summary>Download covers and a short trailer loop from Steam, the Microsoft Store or the game's website for the games in the library (cached locally).</summary>
    public bool ShowGameFootage { get; set; } = true;

    /// <summary>Ask GitHub once a day whether there is a newer avgstef.</summary>
    public bool CheckForNewVersion { get; set; } = true;

    /// <summary>When avgstef last asked for a newer version (state, not a preference).</summary>
    public DateTimeOffset? LastVersionCheck { get; set; }

    /// <summary>The newest version the user was told about (state, not a preference).</summary>
    public string? NotifiedVersion { get; set; }

    /// <summary>Try to create a Windows restore point before avgstef applies tweaks or removes apps (needs administrator).</summary>
    public bool CreateRestorePointBeforeChanges { get; set; } = true;

    /// <summary>Start avgstef when the user signs in to Windows (per-user Run entry).</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>When started with Windows, open minimized to the taskbar.</summary>
    public bool StartMinimized { get; set; } = true;

    // ------------------------------------------------------------------ Appearance

    /// <summary>Accent used when <see cref="Accent"/> is Custom, as #RRGGBB.</summary>
    public string CustomAccentColor { get; set; } = "#FF7A1A";

    public SurfaceStyle Surface { get; set; } = SurfaceStyle.Graphite;

    public GlowLevel Glow { get; set; } = GlowLevel.Normal;

    /// <summary>How much of the blurred wallpaper shows through the window: 0 is solid, 100 very clear.</summary>
    public int Transparency { get; set; } = 60;

    /// <summary>How long lists glide after the mouse wheel: 0 = not at all, 1 = short, 2 = smooth, 3 = long.</summary>
    public int Scrolling { get; set; } = 2;

    public CornerStyle Corners { get; set; } = CornerStyle.Rounded;

    /// <summary>Interface scale in percent (80–150).</summary>
    public int InterfaceScale { get; set; } = 100;

    public AnimationSpeed AnimationSpeed { get; set; } = AnimationSpeed.Normal;

    public DockPosition DockPosition { get; set; } = DockPosition.Bottom;

    public BackgroundPattern BackgroundPattern { get; set; } = BackgroundPattern.None;

    public bool ShowHubConnectors { get; set; } = true;

    /// <summary>Name used in greetings; empty means the PC name.</summary>
    public string DisplayName { get; set; } = string.Empty;

    public UiFont Font { get; set; } = UiFont.Auto;

    // ------------------------------------------------------------------ Update Center (Phase 7)

    /// <summary>Hours between automatic update checks while avgstef runs; 0 turns them off.</summary>
    public int UpdateCheckIntervalHours { get; set; } = 24;

    /// <summary>Also ask Windows Update during scheduled checks (slower; read-only).</summary>
    public bool IncludeWindowsUpdateInChecks { get; set; }

    public avgstef.Core.Updates.SoftwareUpdateMode SoftwareUpdateMode { get; set; } = avgstef.Core.Updates.SoftwareUpdateMode.Notify;

    public int MaintenanceWindowStartHour { get; set; } = 12;

    public int MaintenanceWindowEndHour { get; set; } = 14;

    /// <summary>WinGet ids that are never updated automatically or by "Update all".</summary>
    public List<string> PinnedPackageIds { get; set; } = [];

    /// <summary>When avgstef last checked for updates (state, not a preference).</summary>
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>The day avgstef last finished updating apps by itself (state, not a preference).</summary>
    public DateOnly? LastAutomaticUpdate { get; set; }

    // ------------------------------------------------------------------ Alerts (Phase 7)

    public bool AlertsEnabled { get; set; } = true;

    public int CpuAlertPercent { get; set; } = 90;

    public int MemoryAlertPercent { get; set; } = 90;

    public int LowDiskAlertPercent { get; set; } = 10;

    /// <summary>Warn when the graphics card stays this hot without a game; 0 never warns.</summary>
    public int HeatAlertCelsius { get; set; } = 85;

    // ------------------------------------------------------------------ Maintenance (Phase 8)

    /// <summary>Days between cleanup reminders; 0 turns them off.</summary>
    public int CleanupReminderDays { get; set; } = 30;

    /// <summary>When the user last ran a cleanup (state, not a preference).</summary>
    public DateTimeOffset? LastCleanup { get; set; }

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.PinnedPackageIds = PinnedPackageIds is null ? new List<string>() : new List<string>(PinnedPackageIds);
        return copy;
    }

    public bool HasSameAppearance(AppSettings other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Accent == other.Accent
            && string.Equals(CustomAccentColor, other.CustomAccentColor, StringComparison.OrdinalIgnoreCase)
            && Surface == other.Surface
            && Glow == other.Glow
            && Transparency == other.Transparency
            && Scrolling == other.Scrolling
            && Corners == other.Corners
            && InterfaceScale == other.InterfaceScale
            && EnableAnimations == other.EnableAnimations
            && AnimationSpeed == other.AnimationSpeed
            && DockPosition == other.DockPosition
            && BackgroundPattern == other.BackgroundPattern
            && ShowHubConnectors == other.ShowHubConnectors
            && string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal)
            && Font == other.Font;
    }

    /// <summary>Copies only the appearance settings from <paramref name="source"/>.</summary>
    public void CopyAppearanceFrom(AppSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Accent = source.Accent;
        CustomAccentColor = source.CustomAccentColor;
        Surface = source.Surface;
        Glow = source.Glow;
        Transparency = source.Transparency;
        Scrolling = source.Scrolling;
        Corners = source.Corners;
        InterfaceScale = source.InterfaceScale;
        EnableAnimations = source.EnableAnimations;
        AnimationSpeed = source.AnimationSpeed;
        DockPosition = source.DockPosition;
        BackgroundPattern = source.BackgroundPattern;
        ShowHubConnectors = source.ShowHubConnectors;
        DisplayName = source.DisplayName;
        Font = source.Font;
    }

    public bool HasSameValues(AppSettings other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return HasSameAppearance(other)
            && MonitoringRefreshSeconds == other.MonitoringRefreshSeconds
            && MinimumLogLevel == other.MinimumLogLevel
            && ShowInformationalNotifications == other.ShowInformationalNotifications
            && LogRetentionDays == other.LogRetentionDays
            && DownloadAppIcons == other.DownloadAppIcons
            && ShowGameFootage == other.ShowGameFootage
            && CheckForNewVersion == other.CheckForNewVersion
            && CreateRestorePointBeforeChanges == other.CreateRestorePointBeforeChanges
            && StartWithWindows == other.StartWithWindows
            && StartMinimized == other.StartMinimized
            && UpdateCheckIntervalHours == other.UpdateCheckIntervalHours
            && IncludeWindowsUpdateInChecks == other.IncludeWindowsUpdateInChecks
            && SoftwareUpdateMode == other.SoftwareUpdateMode
            && MaintenanceWindowStartHour == other.MaintenanceWindowStartHour
            && MaintenanceWindowEndHour == other.MaintenanceWindowEndHour
            && (PinnedPackageIds ?? []).SequenceEqual(other.PinnedPackageIds ?? [], StringComparer.OrdinalIgnoreCase)
            && AlertsEnabled == other.AlertsEnabled
            && CpuAlertPercent == other.CpuAlertPercent
            && MemoryAlertPercent == other.MemoryAlertPercent
            && LowDiskAlertPercent == other.LowDiskAlertPercent
            && HeatAlertCelsius == other.HeatAlertCelsius
            && CleanupReminderDays == other.CleanupReminderDays;
    }
}
