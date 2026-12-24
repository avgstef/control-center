namespace avgstef.Core.Modules;

public enum ModuleAvailability
{
    /// <summary>Implemented and usable in this build.</summary>
    Available,

    /// <summary>On the roadmap; its page states this and offers no actions.</summary>
    Planned,
}

/// <summary>Stable identifiers for avgstef's modules. Used for navigation and persisted state.</summary>
public static class ModuleIds
{
    public const string Home = "home";
    public const string Dashboard = "dashboard";
    public const string Software = "software";
    public const string Optimization = "optimization";
    public const string Debloat = "debloat";
    public const string Drivers = "drivers";
    public const string Personalization = "personalization";
    public const string Recovery = "recovery";
    /// <summary>Old id of the Update Center, now the Updates tab of Apps &amp; Updates; navigating to it opens that tab.</summary>
    public const string Updates = "updates";

    /// <summary>The cleanup part of the Maintenance page.</summary>
    public const string Cleanup = "cleanup";

    /// <summary>The startup apps part of the Maintenance page.</summary>
    public const string Startup = "startup";
    public const string Gaming = "gaming";

    /// <summary>The library with footage and per-game settings.</summary>
    public const string Games = "games";
    public const string Monitoring = "monitoring";
    public const string Maintenance = "maintenance";
    public const string Settings = "settings";
    public const string Overlay = "overlay";
    public const string Widgets = "widgets";
    public const string BlindTest = "blindtest";
    public const string Tune = "tune";

    /// <summary>Profiles, graphics card, fans and processor.</summary>
    public const string Performance = "performance";

    /// <summary>Measures frame rates before and after a change.</summary>
    public const string FrameTest = "frametest";

    /// <summary>DNS, delay and who uses the connection.</summary>
    public const string Network = "network";
    public const string Care = "care";

    /// <summary>The check before a match and the clean match.</summary>
    public const string Match = "match";

    /// <summary>Explains tweaks from the internet.</summary>
    public const string TweakCheck = "tweakcheck";

    /// <summary>Everything avgstef changed on this PC.</summary>
    public const string Changes = "changes";

    /// <summary>Crashes Windows recorded, explained.</summary>
    public const string Crashes = "crashes";
}

/// <summary>Describes one feature module for navigation, search and roadmap display.</summary>
/// <param name="IconKey">Resource key of the module's icon geometry in the avgstef design system.</param>
public sealed record ModuleDescriptor(
    string Id,
    string Title,
    string Summary,
    string IconKey,
    int RoadmapPhase,
    ModuleAvailability Availability,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> PlannedCapabilities)
{
    public bool IsAvailable => Availability == ModuleAvailability.Available;

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        var term = query.Trim();
        return Title.Contains(term, StringComparison.OrdinalIgnoreCase)
            || Summary.Contains(term, StringComparison.OrdinalIgnoreCase)
            || Keywords.Any(k => k.Contains(term, StringComparison.OrdinalIgnoreCase));
    }
}

public interface IModuleCatalog
{
    IReadOnlyList<ModuleDescriptor> Modules { get; }

    ModuleDescriptor? Find(string id);

    IReadOnlyList<ModuleDescriptor> Search(string query);
}
