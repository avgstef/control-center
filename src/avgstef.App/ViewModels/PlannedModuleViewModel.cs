using avgstef.Core.Modules;

namespace avgstef.App.ViewModels;

/// <summary>
/// Page for a module that is on the roadmap but not built yet. It states that plainly and lists
/// what the module will do. It deliberately has no action buttons.
/// </summary>
public sealed class PlannedModuleViewModel : IHasHeroStats
{
    public PlannedModuleViewModel(ModuleDescriptor module)
    {
        Module = module ?? throw new ArgumentNullException(nameof(module));
        HeroStats =
        [
            new HeroStat("Status", "Planned", "Icon.Roadmap"),
            new HeroStat("Phase", module.RoadmapPhase.ToString(System.Globalization.CultureInfo.CurrentCulture), "Icon.Clock"),
            new HeroStat("Features", module.PlannedCapabilities.Count.ToString(System.Globalization.CultureInfo.CurrentCulture), "Icon.Sparkle"),
        ];
    }

    public IReadOnlyList<HeroStat> HeroStats { get; }

    public ModuleDescriptor Module { get; }

    public string Title => Module.Title;

    public string Summary => Module.Summary;

    public string IconKey => Module.IconKey;

    public string StatusLabel => $"Planned · Phase {Module.RoadmapPhase}";

    public string StatusDescription =>
        $"{Module.Title} is not available in this build. It is scheduled for Phase {Module.RoadmapPhase} of the avgstef roadmap. Nothing on this page changes your system.";

    public IReadOnlyList<string> PlannedCapabilities => Module.PlannedCapabilities;
}

/// <summary>A feature that is visible in the UI as planned, so users know it is coming and that it is not active.</summary>
public sealed record PlannedFeature(string Title, string Description, int Phase, string IconKey)
{
    public string PhaseLabel => $"Phase {Phase}";
}
