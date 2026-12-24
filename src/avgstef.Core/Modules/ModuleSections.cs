namespace avgstef.Core.Modules;

/// <summary>One tab of an area.</summary>
/// <param name="Target">A module, or a part of one as "module:section". Both can be given to the navigation as they are.</param>
public sealed record AreaTab(string Target, string Title)
{
    public string ModuleId => ModuleSections.Split(Target).Module;

    public string? Section => ModuleSections.Split(Target).Section;
}

/// <summary>A place in the sidebar with its tabs.</summary>
/// <param name="Id">The module that opens first; it is also the id of the area.</param>
public sealed record Area(string Id, string Title, IReadOnlyList<AreaTab> Tabs);

/// <summary>
/// The page map: seven areas, each with the pages that belong together. Every module belongs to at least one of them, so the
/// sidebar and the tabs always show where you are.
/// </summary>
public static class ModuleSections
{
    /// <summary>The parts of the game tools page, spread over the areas they belong to.</summary>
    public const string Sessions = ModuleIds.Gaming + ":Sessions";

    public const string Boost = ModuleIds.Gaming + ":Boost";
    public const string GameTweaks = ModuleIds.Gaming + ":Tweaks";
    public const string GameCaches = ModuleIds.Gaming + ":Cleanup";
    public const string Display = ModuleIds.Gaming + ":Display";
    public const string Controller = ModuleIds.Gaming + ":Input";

    public const string Graphics = ModuleIds.Performance + ":graphics";
    public const string Processor = ModuleIds.Performance + ":processor";
    public const string Fans = ModuleIds.Performance + ":fans";

    public const string Numbers = ModuleIds.Overlay + ":numbers";
    public const string Crosshair = ModuleIds.Overlay + ":crosshair";
    public const string Shortcuts = ModuleIds.Overlay + ":shortcuts";

    public static IReadOnlyList<Area> Areas { get; } =
    [
        new(ModuleIds.Home, "Home", [new(ModuleIds.Home, "Home")]),
        new(ModuleIds.Games, "Games", [new(ModuleIds.Games, "Library"), new(Sessions, "Sessions"), new(Boost, "Game Boost"), new(ModuleIds.Match, "Match check")]),
        new(ModuleIds.Performance, "Performance",
            [new(Graphics, "Graphics card"), new(Processor, "Processor"), new(Fans, "Fans"), new(ModuleIds.Monitoring, "Live readings"), new(ModuleIds.Dashboard, "This PC")]),
        new(ModuleIds.Tune, "Tune",
            [
                new(ModuleIds.Tune, "Levels"), new(ModuleIds.Optimization, "All tweaks"), new(GameTweaks, "For games"), new(ModuleIds.TweakCheck, "Check a tweak"),
                new(ModuleIds.Debloat, "Preinstalled apps"), new(ModuleIds.Personalization, "Windows look"),
            ]),
        new(ModuleIds.FrameTest, "Measure",
            [
                new(ModuleIds.FrameTest, "FPS test"), new(ModuleIds.BlindTest, "Blind test"), new(ModuleIds.Network, "Network"),
                new(Display, "Display"), new(Controller, "Controller"),
            ]),
        new(ModuleIds.Overlay, "Overlay", [new(Numbers, "Numbers"), new(Crosshair, "Crosshair"), new(ModuleIds.Widgets, "Widgets"), new(Shortcuts, "Shortcuts")]),
        new(ModuleIds.Care, "Care",
            [
                new(ModuleIds.Care, "Check-up"), new(ModuleIds.Changes, "Changes"), new(ModuleIds.Crashes, "Crashes"), new(ModuleIds.Maintenance, "Clean up"), new(GameCaches, "Game caches"), new(ModuleIds.Software, "Apps"),
                new(ModuleIds.Drivers, "Drivers"), new(ModuleIds.Recovery, "Backups"),
            ]),
    ];

    public static IReadOnlyList<string> Rail { get; } = Areas.Select(a => a.Id).ToList();

    /// <summary>Splits "module:section"; the section is null when only a module is named.</summary>
    public static (string Module, string? Section) Split(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var colon = target.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? (target, null) : (target[..colon], target[(colon + 1)..]);
    }

    /// <summary>The tab that shows a module, or this part of it. A module without a section means its first tab.</summary>
    public static (Area Area, AreaTab Tab)? Find(string moduleId, string? section = null)
    {
        var all = Areas.SelectMany(a => a.Tabs, (area, tab) => (Area: area, Tab: tab)).Where(t => string.Equals(t.Tab.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase)).ToList();
        if (all.Count == 0)
        {
            return null;
        }

        var exact = all.FirstOrDefault(t => string.Equals(t.Tab.Section, section, StringComparison.OrdinalIgnoreCase));
        return exact.Tab is null ? all[0] : exact;
    }

    /// <summary>The rail place a module belongs to, or null for Settings, which stands on its own.</summary>
    public static string? SectionOf(string moduleId, string? section = null) => Find(moduleId, section)?.Area.Id;

    /// <summary>True for the pages the demo shows in full.</summary>
    public static bool IsPlace(string moduleId) => Rail.Contains(moduleId, StringComparer.Ordinal) || moduleId is ModuleIds.Network or ModuleIds.Widgets or ModuleIds.Changes or ModuleIds.Crashes or ModuleIds.TweakCheck or ModuleIds.Match;

    /// <summary>Where a page is found, for example "Tune › Preinstalled apps".</summary>
    public static string? PathOf(string target)
    {
        var (module, section) = Split(target);
        return Find(module, section) is { } found ? found.Area.Tabs.Count == 1 ? found.Area.Title : $"{found.Area.Title} › {found.Tab.Title}" : null;
    }
}
