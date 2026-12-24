namespace avgstef.App.Services;

/// <summary>One-line explanations for the figures in page headers, shown when hovering a stat card.</summary>
public static class HeroStatHints
{
    private static readonly Dictionary<string, string> StatHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Health"] = "An overall score from processor, memory, storage and battery readings.",
        ["CPU"] = "Processor load right now, averaged over all cores.",
        ["Memory"] = "How much of the installed memory (RAM) is in use.",
        ["Uptime"] = "Time since Windows last started.",
        ["Running as"] = "Whether avgstef has administrator rights. It never elevates on its own.",
        ["Battery"] = "Battery charge, when this PC has one.",
        ["GPU load"] = "Graphics card load reported by the driver.",
        ["Disks"] = "Number of drives found on this PC.",
        ["Applied"] = "Tweaks currently active on this PC.",
        ["Undoable"] = "Applied tweaks that have a backup and can be reverted.",
        ["Undoable tweaks"] = "Applied tweaks that have a backup and can be reverted.",
        ["Selected"] = "Items ticked and ready for the next action.",
        ["Mode"] = "Which preset is selected.",
        ["Suggested"] = "Apps the chosen level suggests removing.",
        ["Protected"] = "System apps that are locked and cannot be removed.",
        ["Removed"] = "Apps removed so far; they can be put back in Care, Backups.",
        ["Removed apps"] = "Apps removed in Tune, Preinstalled apps; they can be reinstalled.",
        ["Games"] = "Games found in your library.",
        ["Game Boost"] = "Whether Game Boost will tune the PC when a game starts.",
        ["Playing"] = "The game running right now, if any.",
        ["Sessions"] = "Recorded gaming sessions with reports.",
        ["Drivers"] = "Drivers installed on this PC.",
        ["Problems"] = "Devices that report an error or a missing driver.",
        ["Third-party"] = "Drivers not supplied by Microsoft; these are the ones worth backing up.",
        ["Driver updates"] = "Driver updates offered by Windows Update.",
        ["Can be freed"] = "Space the last scan found that cleanup can give back.",
        ["Startup apps on"] = "Apps that start when you sign in.",
        ["Free on system drive"] = "Free space on the drive where Windows is installed.",
        ["Last cleanup"] = "When cleanup last ran.",
        ["Restore point"] = "The most recent Windows restore point.",
        ["Backups"] = "Backups created by avgstef.",
        ["App updates"] = "Apps with a newer version available.",
        ["Windows updates"] = "Updates offered by Windows Update.",
        ["Pinned"] = "Apps kept at their current version.",
        ["Last check"] = "When updates were last checked.",
        ["WinGet"] = "The Windows Package Manager that installs apps from official sources.",
        ["Installed"] = "Apps installed on this PC.",
        ["Updates"] = "Apps with updates available.",
        ["Catalog"] = "Apps available to install.",
        ["Windows mode"] = "Light or dark mode for Windows.",
        ["Changed from default"] = "Settings that differ from the Windows default.",
        ["Profiles"] = "Saved personalization profiles.",
        ["Look"] = "The current surface style.",
        ["Accent"] = "The accent colour used across avgstef.",
        ["Scale"] = "Size of everything in avgstef.",
        ["Motion"] = "How lively animations are.",
    };

    public static string? For(string? label) =>
        label is not null && StatHints.TryGetValue(label, out var hint) ? hint : null;
}
