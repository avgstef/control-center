using System.Globalization;

namespace avgstef.Core.Configuration;

/// <summary>
/// Validates settings read from disk (which may be hand-edited or imported) and repairs
/// out-of-range values in place. Returns a human-readable description of each correction.
/// </summary>
public static class AppSettingsMigrator
{
    /// <summary>Upgrades settings written by an older schema. Returns true when anything changed.</summary>
    public static bool Migrate(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.SchemaVersion is < 1 or >= AppSettings.CurrentSchemaVersion)
        {
            return false;
        }

        // Earlier schemas forced the accent during the default changes, so a stored value is not a deliberate choice.
        if (settings.SchemaVersion < 3)
        {
            settings.Accent = AccentTheme.Orange;
        }

        if (settings.SchemaVersion < 4)
        {
            settings.Surface = SurfaceStyle.Graphite;
            settings.Corners = CornerStyle.Rounded;
            settings.BackgroundPattern = BackgroundPattern.None;
            settings.Font = UiFont.Auto;
        }

        // Schema 5 brought the light and the see-through window; both were off before because they did not exist.
        settings.Glow = GlowLevel.Normal;

        settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        return true;
    }
}

public static class AppSettingsValidator
{
    public const int MinRefreshSeconds = 1;
    public const int MaxRefreshSeconds = 10;
    public const int MinRetentionDays = 1;
    public const int MaxRetentionDays = 365;
    public const int MinScale = 80;
    public const int MaxScale = 150;
    public const int MaxDisplayNameLength = 40;

    private static int ClampPercent(int value, int min, int max, int fallback, string name, List<string> issues)
    {
        if (value >= min && value <= max)
        {
            return value;
        }

        issues.Add(string.Create(CultureInfo.InvariantCulture, $"{name} threshold {value}% was reset to {fallback}%."));
        return fallback;
    }

    public static bool IsHexColor(string? value)
        => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    public static IReadOnlyList<string> Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var issues = new List<string>();

        if (settings.SchemaVersion < 1)
        {
            issues.Add(string.Create(CultureInfo.InvariantCulture,
                $"Schema version {settings.SchemaVersion} is invalid and was reset to {AppSettings.CurrentSchemaVersion}."));
            settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        }
        else if (settings.SchemaVersion > AppSettings.CurrentSchemaVersion)
        {
            issues.Add(string.Create(CultureInfo.InvariantCulture,
                $"Settings were written by a newer avgstef (schema {settings.SchemaVersion}). Values this version does not understand were ignored."));
        }

        if (!Enum.IsDefined(settings.Accent))
        {
            issues.Add($"Unknown accent '{settings.Accent}' was replaced with {AccentTheme.Orange}.");
            settings.Accent = AccentTheme.Orange;
        }

        if (!Enum.IsDefined(settings.Surface))
        {
            issues.Add("Unknown surface style was reset.");
            settings.Surface = SurfaceStyle.Graphite;
        }

        if (!Enum.IsDefined(settings.Glow))
        {
            issues.Add("Unknown glow level was reset.");
            settings.Glow = GlowLevel.Normal;
        }

        if (settings.Transparency is < 0 or > 100)
        {
            issues.Add("Transparency was reset.");
            settings.Transparency = 60;
        }

        if (settings.Scrolling is < 0 or > 3)
        {
            issues.Add("Scrolling was reset.");
            settings.Scrolling = 2;
        }

        if (!Enum.IsDefined(settings.Corners))
        {
            issues.Add("Unknown corner style was reset.");
            settings.Corners = CornerStyle.Rounded;
        }

        if (!Enum.IsDefined(settings.AnimationSpeed))
        {
            issues.Add("Unknown animation speed was reset.");
            settings.AnimationSpeed = AnimationSpeed.Normal;
        }

        if (!Enum.IsDefined(settings.DockPosition))
        {
            issues.Add("Unknown dock position was reset.");
            settings.DockPosition = DockPosition.Bottom;
        }

        if (!Enum.IsDefined(settings.BackgroundPattern))
        {
            issues.Add("Unknown background pattern was reset.");
            settings.BackgroundPattern = BackgroundPattern.None;
        }

        if (!IsHexColor(settings.CustomAccentColor))
        {
            issues.Add($"Custom accent '{settings.CustomAccentColor}' is not a #RRGGBB colour and was reset.");
            settings.CustomAccentColor = "#FF7A1A";
        }

        if (settings.InterfaceScale is < MinScale or > MaxScale)
        {
            var clamped = Math.Clamp(settings.InterfaceScale, MinScale, MaxScale);
            issues.Add(string.Create(CultureInfo.InvariantCulture, $"Interface scale {settings.InterfaceScale}% was set to {clamped}%."));
            settings.InterfaceScale = clamped;
        }

        var name = settings.DisplayName ?? string.Empty;
        var cleaned = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length > MaxDisplayNameLength)
        {
            cleaned = cleaned[..MaxDisplayNameLength];
        }

        if (!string.Equals(cleaned, settings.DisplayName, StringComparison.Ordinal))
        {
            settings.DisplayName = cleaned;
        }

        if (!Enum.IsDefined(settings.Font))
        {
            issues.Add("Unknown interface font was reset.");
            settings.Font = UiFont.Auto;
        }

        if (!Updates.UpdateSchedule.IntervalChoices.Contains(settings.UpdateCheckIntervalHours))
        {
            issues.Add(string.Create(CultureInfo.InvariantCulture, $"Update check interval {settings.UpdateCheckIntervalHours} h was reset to 24 h."));
            settings.UpdateCheckIntervalHours = 24;
        }

        if (!Enum.IsDefined(settings.SoftwareUpdateMode))
        {
            issues.Add("Unknown software update mode was reset to notify only.");
            settings.SoftwareUpdateMode = Updates.SoftwareUpdateMode.Notify;
        }

        if (settings.MaintenanceWindowStartHour is < 0 or > 23 || settings.MaintenanceWindowEndHour is < 0 or > 23)
        {
            issues.Add("The maintenance window was outside 0–23 h and was reset.");
            settings.MaintenanceWindowStartHour = 12;
            settings.MaintenanceWindowEndHour = 14;
        }

        settings.PinnedPackageIds = (settings.PinnedPackageIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && id.Length <= 128 && id.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or '+'))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .ToList();

        settings.CpuAlertPercent = ClampPercent(settings.CpuAlertPercent, 50, 100, 90, "CPU alert", issues);
        settings.MemoryAlertPercent = ClampPercent(settings.MemoryAlertPercent, 50, 100, 90, "Memory alert", issues);
        settings.HeatAlertCelsius = settings.HeatAlertCelsius <= 0 ? 0 : ClampPercent(settings.HeatAlertCelsius, 60, 100, 85, "Heat alert", issues);
        settings.LowDiskAlertPercent = ClampPercent(settings.LowDiskAlertPercent, 1, 50, 10, "Low disk alert", issues);

        if (settings.CleanupReminderDays is not (0 or 7 or 14 or 30))
        {
            issues.Add(string.Create(CultureInfo.InvariantCulture, $"Cleanup reminder every {settings.CleanupReminderDays} days was reset to 30."));
            settings.CleanupReminderDays = 30;
        }

        if (!Enum.IsDefined(settings.MinimumLogLevel))
        {
            issues.Add($"Unknown log level '{settings.MinimumLogLevel}' was replaced with {DiagnosticLevel.Information}.");
            settings.MinimumLogLevel = DiagnosticLevel.Information;
        }

        if (settings.MonitoringRefreshSeconds is < MinRefreshSeconds or > MaxRefreshSeconds)
        {
            var clamped = Math.Clamp(settings.MonitoringRefreshSeconds, MinRefreshSeconds, MaxRefreshSeconds);
            issues.Add(string.Create(CultureInfo.InvariantCulture,
                $"Monitoring refresh of {settings.MonitoringRefreshSeconds}s is outside {MinRefreshSeconds}-{MaxRefreshSeconds}s and was set to {clamped}s."));
            settings.MonitoringRefreshSeconds = clamped;
        }

        if (settings.LogRetentionDays is < MinRetentionDays or > MaxRetentionDays)
        {
            var clamped = Math.Clamp(settings.LogRetentionDays, MinRetentionDays, MaxRetentionDays);
            issues.Add(string.Create(CultureInfo.InvariantCulture,
                $"Log retention of {settings.LogRetentionDays} days is outside {MinRetentionDays}-{MaxRetentionDays} and was set to {clamped}."));
            settings.LogRetentionDays = clamped;
        }

        return issues;
    }
}
