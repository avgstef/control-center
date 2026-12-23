namespace avgstef.Core.Modules;

/// <summary>
/// The places in the side rail. Every module belongs to one of them, so the rail always shows where you are,
/// even on a detail page.
/// </summary>
public static class ModuleSections
{
    public static IReadOnlyList<string> Rail { get; } =
        [ModuleIds.Home, ModuleIds.Games, ModuleIds.Performance, ModuleIds.Tune, ModuleIds.Care, ModuleIds.FrameTest, ModuleIds.Network, ModuleIds.Overlay, ModuleIds.Widgets];

    public static IReadOnlyList<string> TuneModules { get; } = [ModuleIds.Optimization, ModuleIds.Debloat, ModuleIds.Personalization];

    public static IReadOnlyList<string> CareModules { get; } =
        [ModuleIds.Software, ModuleIds.Maintenance, ModuleIds.Drivers, ModuleIds.Recovery, ModuleIds.Monitoring, ModuleIds.Dashboard];

    /// <summary>The rail place a module belongs to, or null for Settings, which stands on its own.</summary>
    public static string? SectionOf(string moduleId)
    {
        if (Rail.Contains(moduleId, StringComparer.Ordinal))
        {
            return moduleId;
        }

        return moduleId == ModuleIds.Gaming ? ModuleIds.Games
            : moduleId == ModuleIds.BlindTest ? ModuleIds.FrameTest
            : TuneModules.Contains(moduleId, StringComparer.Ordinal) ? ModuleIds.Tune
            : CareModules.Contains(moduleId, StringComparer.Ordinal) ? ModuleIds.Care
            : null;
    }

    /// <summary>True for a page that is a place in the rail itself rather than a detail page inside one.</summary>
    public static bool IsPlace(string moduleId) => Rail.Contains(moduleId, StringComparer.Ordinal);
}
