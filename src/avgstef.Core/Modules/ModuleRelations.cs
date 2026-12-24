namespace avgstef.Core.Modules;

/// <summary>Which modules are naturally visited next from a given module; shown as linked bubbles in each page hero.</summary>
public static class ModuleRelations
{
    private static readonly IReadOnlyDictionary<string, string[]> Map = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [ModuleIds.Dashboard] = [ModuleIds.Monitoring, ModuleIds.Maintenance, ModuleIds.Software],
        [ModuleIds.Monitoring] = [ModuleIds.Dashboard, ModuleIds.Drivers, ModuleIds.Gaming],
        [ModuleIds.Software] = [ModuleIds.Drivers, ModuleIds.Debloat, ModuleIds.Recovery],
        [ModuleIds.Gaming] = [ModuleIds.Optimization, ModuleIds.Drivers, ModuleIds.Monitoring],
        [ModuleIds.Games] = [ModuleIds.Gaming, ModuleIds.Overlay, ModuleIds.Tune],
        [ModuleIds.Optimization] = [ModuleIds.Gaming, ModuleIds.Recovery, ModuleIds.Debloat],
        [ModuleIds.Debloat] = [ModuleIds.Software, ModuleIds.Optimization, ModuleIds.Recovery],
        [ModuleIds.Drivers] = [ModuleIds.Software, ModuleIds.Recovery, ModuleIds.Monitoring],
        [ModuleIds.Personalization] = [ModuleIds.Settings, ModuleIds.Optimization, ModuleIds.Recovery],
        [ModuleIds.Recovery] = [ModuleIds.Optimization, ModuleIds.Debloat, ModuleIds.Drivers],
        [ModuleIds.Maintenance] = [ModuleIds.Dashboard, ModuleIds.Gaming, ModuleIds.Recovery],
        [ModuleIds.Overlay] = [ModuleIds.Widgets, ModuleIds.Gaming, ModuleIds.Monitoring],
        [ModuleIds.Widgets] = [ModuleIds.Overlay, ModuleIds.Personalization],
        [ModuleIds.BlindTest] = [ModuleIds.Gaming, ModuleIds.Tune],
        [ModuleIds.Performance] = [ModuleIds.Tune, ModuleIds.FrameTest, ModuleIds.Monitoring],
        [ModuleIds.FrameTest] = [ModuleIds.BlindTest, ModuleIds.Performance, ModuleIds.Overlay],
        [ModuleIds.Network] = [ModuleIds.Gaming, ModuleIds.Tune, ModuleIds.Monitoring],
        [ModuleIds.Tune] = [ModuleIds.Optimization, ModuleIds.Debloat, ModuleIds.Personalization],
        [ModuleIds.Match] = [ModuleIds.Games, ModuleIds.Network, ModuleIds.Overlay],
        [ModuleIds.TweakCheck] = [ModuleIds.Optimization, ModuleIds.Changes],
        [ModuleIds.Crashes] = [ModuleIds.Drivers, ModuleIds.Changes, ModuleIds.Monitoring],
        [ModuleIds.Changes] = [ModuleIds.Tune, ModuleIds.Recovery, ModuleIds.Debloat],
        [ModuleIds.Care] = [ModuleIds.Maintenance, ModuleIds.Software, ModuleIds.Drivers],
        [ModuleIds.Settings] = [ModuleIds.Personalization, ModuleIds.Recovery, ModuleIds.Dashboard],
    };

    public static IReadOnlyList<string> For(string moduleId)
        => Map.TryGetValue(moduleId, out var related) ? related : [];
}
