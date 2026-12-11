using avgstef.Core.Optimization;
using avgstef.Core.Results;

namespace avgstef.Core.Personalization;

public enum WindowsOptionCategory
{
    Theme,
    Taskbar,
    Start,
    FileExplorer,
    Desktop,
}

/// <summary>One per-user (HKCU) DWORD value that a choice sets.</summary>
public sealed record OptionSetting(string KeyPath, string ValueName, int Value)
{
    public string DisplayPath => $"HKCU\\{KeyPath}\\{ValueName}";
}

/// <summary>One selectable state of a Windows option, e.g. "Dark" for app mode.</summary>
/// <param name="IsWindowsDefault">This is how Windows behaves when the values are not set at all.</param>
public sealed record WindowsOptionChoice(string Id, string Label, IReadOnlyList<OptionSetting> Settings, bool IsWindowsDefault = false);

/// <summary>A Windows appearance option that avgstef can read and change (per-user only, never machine-wide).</summary>
public sealed record WindowsOption(
    string Id,
    string Title,
    WindowsOptionCategory Category,
    string Description,
    string IconKey,
    TweakEffect Effect,
    IReadOnlyList<WindowsOptionChoice> Choices,
    int MinimumBuild = 0,
    string? Note = null)
{
    public WindowsOptionChoice? FindChoice(string? id) => id is null ? null : Choices.FirstOrDefault(c => c.Id == id);

    public WindowsOptionChoice? DefaultChoice => Choices.FirstOrDefault(c => c.IsWindowsDefault);
}

/// <summary>
/// A named set of Windows option choices and, optionally, a wallpaper. Profiles hold only choice ids that avgstef knows,
/// never commands, so applying one can only ever set the documented values in <see cref="WindowsOption"/>.
/// </summary>
public sealed record PersonalizationProfile(
    string Name,
    IReadOnlyDictionary<string, string> Choices,
    string? Wallpaper,
    DateTimeOffset Created,
    bool IsBuiltIn = false,
    string Description = "");

public sealed record ProfileDifference(string OptionId, string OptionTitle, string CurrentLabel, string NewLabel);

public sealed record ProfileImportResult(PersonalizationProfile? Profile, IReadOnlyList<string> Warnings, string? Error)
{
    public bool Succeeded => Profile is not null;
}

/// <summary>The outcome of applying choices: each option either changed (and was verified) or failed with a reason.</summary>
public sealed record PersonalizationResult(
    IReadOnlyList<string> Applied,
    IReadOnlyList<string> Failed,
    bool NeedsExplorerRestart,
    bool WallpaperChanged)
{
    public bool Succeeded => Failed.Count == 0;

    public bool ChangedAnything => Applied.Count > 0 || WallpaperChanged;

    public static PersonalizationResult Nothing { get; } = new([], [], false, false);
}

/// <summary>Reads and sets the desktop wallpaper.</summary>
public interface IWallpaperService
{
    string? GetCurrent();

    OperationResult Set(string path);
}

/// <summary>Tells Windows and Explorer that personalization settings changed so they refresh without a restart where possible.</summary>
public interface ISettingsBroadcaster
{
    void NotifySettingsChanged();
}

public static class WallpaperFiles
{
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp",
    };

    /// <summary>A wallpaper must be an existing local image file; network paths and other file types are refused.</summary>
    public static bool IsAcceptable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        return Extensions.Contains(Path.GetExtension(path)) && File.Exists(path);
    }
}
