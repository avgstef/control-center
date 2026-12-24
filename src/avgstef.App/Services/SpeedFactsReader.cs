using avgstef.App.Demo;
using avgstef.Core.Gaming;
using avgstef.Core.Performance;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>Collects what the search for lost speed needs. Everything is only read; what cannot be read stays unknown.</summary>
public sealed class SpeedFactsReader(
    InventoryService inventory,
    IDisplayService displays,
    IGraphicsCard card,
    IPerformanceSource performance,
    IPowerModeSwitcher power,
    IProcessorPower processor,
    ILogger<SpeedFactsReader> logger)
{
    public async Task<SpeedFacts> ReadAsync()
    {
        if (DemoMode.IsOn)
        {
            return Sample(displays.List());
        }

        var hardware = await inventory.GetAsync();
        return await Task.Run(() =>
        {
            var battery = performance.Sample().Battery;
            return new SpeedFacts(
                hardware.MemoryModules,
                hardware.Graphics,
                Try(displays.List) ?? [],
                Try(card.ReadLink),
                battery.Presence == BatteryPresence.Present,
                battery.Presence == BatteryPresence.Present ? battery.IsOnAcPower == false : null,
                Try(() => (object?)power.Read()) as PowerMode?,
                Try(processor.Read)?.MaxState);
        });
    }

    private T? Try<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning(ex, "A reading for the speed check failed");
            return null;
        }
    }

    private static SpeedFacts Sample(IReadOnlyList<DisplayInfo> displays) => new(
        [new MemoryModule("DIMM_A2", 16UL << 30, 2133, "G.Skill", "F4-3600C16-16GTZR"), new MemoryModule("DIMM_B2", 16UL << 30, 2133, "G.Skill", "F4-3600C16-16GTZR")],
        [new GraphicsAdapter("NVIDIA GeForce RTX 4070", "32.0.15.9144", null, 12UL << 30, false, "2560 × 1440 @ 60 Hz")],
        displays, new GraphicsLink("GeForce RTX 4070", 12UL << 30, 16UL << 30, 16, 16), false, null, PowerMode.Balanced, 100);
}
