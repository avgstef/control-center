using System.Globalization;
using System.Text.RegularExpressions;
using avgstef.Core.Gaming;
using avgstef.Core.SystemInfo;

namespace avgstef.Core.Performance;

/// <summary>How the graphics card is connected.</summary>
/// <param name="Window">Bytes of the card's memory the processor can reach at once. 256 MB means that Resizable BAR is off.</param>
/// <param name="Lanes">PCI Express lanes in use now.</param>
/// <param name="MostLanes">Lanes this card and this slot could use together.</param>
public sealed record GraphicsLink(string Card, ulong? Memory, ulong? Window, int? Lanes, int? MostLanes);

/// <summary>What Windows and the drivers report; null means that nobody could say.</summary>
public sealed record SpeedFacts(
    IReadOnlyList<MemoryModule> Memory,
    IReadOnlyList<GraphicsAdapter> Graphics,
    IReadOnlyList<DisplayInfo> Displays,
    GraphicsLink? Link,
    bool IsLaptop,
    bool? OnBattery,
    PowerMode? Mode,
    int? ProcessorMost);

public enum SpeedState
{
    /// <summary>Works as it should.</summary>
    Fine,

    /// <summary>Speed the PC has but does not give.</summary>
    Lost,

    /// <summary>Could not be read, or the reading is no proof.</summary>
    Unknown,
}

/// <param name="Text">What was found, in one or two sentences.</param>
/// <param name="Steps">How to get the speed; empty when nothing is to do.</param>
/// <param name="Target">The page of avgstef where it can be changed, or null when it is changed elsewhere.</param>
public sealed record SpeedFinding(string Name, SpeedState State, string Text, IReadOnlyList<string> Steps, string? Target = null);

/// <summary>
/// Looks for speed the PC should have but does not deliver, such as memory below its rated speed. It only reads, and it says
/// "unknown" when a reading proves nothing.
/// </summary>
public static partial class LostPerformance
{
    private static readonly string[] Bios =
    [
        "Restart the PC and press Del or F2 while the maker’s logo is shown. This opens the BIOS.",
        "Look for XMP, EXPO, DOCP or “Memory profile” and choose the profile with the speed on the label of the memory.",
        "Save and leave with F10. The first start can take a few minutes.",
        "Does the PC crash or not start? Go back to the old setting; the BIOS also returns to it after a few failed starts.",
    ];

    public static IReadOnlyList<SpeedFinding> Look(SpeedFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new[] { MemorySpeed(facts), MemoryChannels(facts), Screen(facts), Cable(facts), Bar(facts), Slot(facts), Processor(facts), Power(facts) }.OfType<SpeedFinding>().ToList();
    }

    private static SpeedFinding MemorySpeed(SpeedFacts facts)
    {
        const string name = "Memory speed";
        var modules = facts.Memory.Where(m => m.SpeedMTs is > 0).ToList();
        if (modules.Count == 0)
        {
            return new SpeedFinding(name, SpeedState.Unknown, "Windows does not report the speed of the memory.", []);
        }

        var now = modules.Min(m => m.SpeedMTs!.Value);
        var rated = modules.Select(m => RatedSpeed(m.PartNumber) ?? 0).Concat(modules.Select(m => m.RatedMTs ?? 0)).Max();
        if (rated > now * 1.04)
        {
            return new SpeedFinding(name, SpeedState.Lost, $"Your memory is made for {rated} MT/s but runs at {now}. Games with a busy processor gain the most from it.", Bios);
        }

        var known = modules.Any(m => RatedSpeed(m.PartNumber) is not null);
        return !known && now is 2133 or 2400 or 2666 or 4800
            ? new SpeedFinding(name, SpeedState.Unknown, $"It runs at {now} MT/s, the basic speed every module starts with. If the label of your memory shows a higher number, the profile in the BIOS is off.", Bios)
            : new SpeedFinding(name, SpeedState.Fine, $"{now} MT/s, as fast as it is made for.", []);
    }

    private static SpeedFinding MemoryChannels(SpeedFacts facts)
    {
        const string name = "Memory modules";
        var modules = facts.Memory.Where(m => m.CapacityBytes > 0).ToList();
        if (modules.Count == 0)
        {
            return new SpeedFinding(name, SpeedState.Unknown, "Windows does not report the memory modules.", []);
        }

        if (modules.Count == 1)
        {
            return facts.IsLaptop
                ? new SpeedFinding(name, SpeedState.Unknown, "Windows reports one module. In some laptops a second one is soldered on and not listed.", [])
                : new SpeedFinding(name, SpeedState.Lost, "Only one module is installed, so the processor reaches the memory through one of its two channels.",
                    ["Add a second module of the same kind; a set of two bought together is the safest choice.", "The manual of the mainboard shows which two slots belong together, usually the second and the fourth."]);
        }

        // Boards name their slots "DIMM_A1", "ChannelA-DIMM0" or "P0 CHANNEL A".
        var channels = modules.Select(m => Channel(m.Slot) ?? Channel(m.Bank)).ToList();
        return channels.All(c => c is not null) && channels.Distinct().Count() == 1
            ? new SpeedFinding(name, SpeedState.Lost, $"All {modules.Count} modules sit in channel {channels[0]}, so the second channel is not used.",
                ["Switch the PC off and unplug it.", "Move one module to a slot of the other channel, usually so that slots 2 and 4 are filled. The manual of the mainboard shows them."])
            : new SpeedFinding(name, SpeedState.Fine, $"{modules.Count} modules, both channels are in use.", []);
    }

    private static string? Channel(string? text) => text is not null && ChannelPattern().Match(text) is { Success: true } match ? match.Groups[1].Value.ToUpperInvariant() : null;

    private static SpeedFinding Screen(SpeedFacts facts)
    {
        const string name = "Refresh rate";
        if (facts.Displays.Count == 0)
        {
            return new SpeedFinding(name, SpeedState.Unknown, "No screen could be read.", []);
        }

        return facts.Displays.Where(d => d.IsBelowMaximum).MaxBy(d => d.MaxRefreshRate - d.CurrentRefreshRate) is { } slow
            ? new SpeedFinding(name, SpeedState.Lost, $"{slow.FriendlyName} runs at {slow.CurrentRefreshRate} Hz and can do {slow.MaxRefreshRate} Hz.", ["Choose the higher rate on the Display page."], Modules.ModuleSections.Display)
            : new SpeedFinding(name, SpeedState.Fine, string.Join(", ", facts.Displays.Select(d => $"{d.CurrentRefreshRate} Hz")) + ", the most this resolution allows here.", []);
    }

    /// <summary>The monitor plugged into the mainboard instead of the graphics card. Normal in a laptop, a mistake in a desktop PC.</summary>
    private static SpeedFinding? Cable(SpeedFacts facts)
    {
        if (facts.IsLaptop || !facts.Graphics.Any(g => IsGamingCard(g.Name)))
        {
            return null;
        }

        var card = facts.Graphics.First(g => IsGamingCard(g.Name));
        var elsewhere = facts.Graphics.FirstOrDefault(g => !IsGamingCard(g.Name) && g.CurrentMode is not null);
        return facts.Graphics.Any(g => IsGamingCard(g.Name) && g.CurrentMode is not null) ? new SpeedFinding("Monitor cable", SpeedState.Fine, $"The monitor is connected to {card.Name}.", [])
            : elsewhere is not null ? new SpeedFinding("Monitor cable", SpeedState.Lost, $"The monitor is connected to {elsewhere.Name}, not to {card.Name}.",
                ["Look at the back of the PC: the ports of the graphics card are lower down and lie side by side in one block.", "Plug the monitor cable in there instead of next to the USB ports."])
            : null;
    }

    private static SpeedFinding? Bar(SpeedFacts facts)
    {
        if (facts.Link is not { Window: { } window, Memory: { } memory } link)
        {
            return facts.Graphics.Any(g => IsGamingCard(g.Name)) ? new SpeedFinding("Resizable BAR", SpeedState.Unknown, "Only NVIDIA’s driver tells avgstef whether it is on.", []) : null;
        }

        if (OldCardPattern().IsMatch(link.Card))
        {
            return null; // these cards never had it
        }

        return window > 512UL << 20 || window >= memory
            ? new SpeedFinding("Resizable BAR", SpeedState.Fine, "On: the processor reaches the whole memory of the graphics card.", [])
            : new SpeedFinding("Resizable BAR", SpeedState.Lost, $"It is off for {link.Card}. It gives a few percent in some games and nothing in others.",
                ["Open the BIOS (press Del or F2 at the start).", "Turn on “Above 4G Decoding” first, then “Re-Size BAR Support”.", "Neither is there? Then the mainboard or its BIOS version does not offer it."]);
    }

    private static SpeedFinding? Slot(SpeedFacts facts)
    {
        if (facts.Link is not { Lanes: { } lanes, MostLanes: { } most } link)
        {
            return null;
        }

        return lanes >= 8 || lanes >= most
            ? lanes <= 4 && !facts.IsLaptop
                ? new SpeedFinding("Graphics card slot", SpeedState.Lost, $"{link.Card} has only {lanes} lanes to the processor.", SlotSteps)
                : new SpeedFinding("Graphics card slot", SpeedState.Fine, $"{lanes} lanes to the processor.", [])
            : new SpeedFinding("Graphics card slot", facts.IsLaptop ? SpeedState.Unknown : SpeedState.Lost, $"{link.Card} uses {lanes} of {most} possible lanes to the processor.{(facts.IsLaptop ? " Laptops do this to save power." : string.Empty)}", facts.IsLaptop ? [] : SlotSteps);
    }

    private static readonly string[] SlotSteps =
    [
        "Is the card in the slot nearest to the processor? The others are often slower.",
        "Switch the PC off, unplug it, take the card out and push it in again until it clicks.",
        "On some mainboards an SSD in a certain slot takes lanes from the graphics card. The manual says which one.",
    ];

    private static SpeedFinding? Processor(SpeedFacts facts) => facts.ProcessorMost switch
    {
        null => null,
        >= 100 => new SpeedFinding("Processor limit", SpeedState.Fine, "The power plan lets the processor use its full speed.", []),
        var most => new SpeedFinding("Processor limit", SpeedState.Lost, $"The power plan holds the processor at {most}% at most, which also switches its boost off.", ["Set the highest processor state to 100% on the Processor page."], Modules.ModuleSections.Processor),
    };

    private static SpeedFinding? Power(SpeedFacts facts)
    {
        if (facts.OnBattery == true)
        {
            return new SpeedFinding("Power", SpeedState.Lost, "The PC runs on battery, and laptops slow down then.", ["Plug the charger in before you play."]);
        }

        return facts.Mode switch
        {
            null => null,
            PowerMode.Efficiency => new SpeedFinding("Power", SpeedState.Lost, "Windows is set to save energy.", ["Choose “Balanced” or “Best performance” on the Home page."], Modules.ModuleIds.Home),
            _ => new SpeedFinding("Power", SpeedState.Fine, "Windows does not hold the PC back.", []),
        };
    }

    private static bool IsGamingCard(string name) => GamingCardPattern().IsMatch(name);

    /// <summary>
    /// The speed that is part of the maker's own number, for example 3600 in F4-3600C16-8GTZR. Many boards report only the
    /// speed in use, so this is often the only trace of the rated one. Null when the number is not of a known kind.
    /// </summary>
    public static int? RatedSpeed(string? partNumber)
    {
        if (string.IsNullOrWhiteSpace(partNumber))
        {
            return null;
        }

        var part = partNumber.Trim().ToUpperInvariant();
        foreach (var (pattern, factor) in new[] { (LongNumber(), 1), (ShortNumber(), 100) })
        {
            if (pattern.Match(part) is { Success: true } match
                && match.Groups.Cast<Group>().Skip(1).FirstOrDefault(g => g.Success) is { } digits
                && int.TryParse(digits.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                // 26 and 29 stand for 2666 and 2933, 53 and 73 for 5333 and 7333.
                var speed = factor == 1 ? value : value switch { 26 => 2666, 29 => 2933, 53 => 5333, 73 => 7333, _ => value * 100 };
                if (speed is >= 2133 and <= 10000)
                {
                    return speed;
                }
            }
        }

        return null;
    }

    [GeneratedRegex(@"^F[45]-(\d{4,5})[CJ]|^CM[A-Z]+\d+GX[45]M\d[A-Z]*(\d{4})|^(?:TL|TF|FF|CT|TT|TD)[A-Z0-9]*D[45]\d+G(\d{4})|^AX[45]U(\d{4})|^P[VS][A-Z0-9]*?[45]\d+G(\d{3}0)C", RegexOptions.CultureInvariant)]
    private static partial Regex LongNumber();

    [GeneratedRegex(@"^KF[45](\d{2})C|^HX4(\d{2})C|^BL\d*K?\d*G(\d{2})C|^CP\d*K?\d*G(\d{2})C", RegexOptions.CultureInvariant)]
    private static partial Regex ShortNumber();

    [GeneratedRegex(@"(?:CHANNEL|CH|DIMM)[\s_\-]*([A-D])(?![A-Z])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ChannelPattern();

    [GeneratedRegex(@"\bGTX?\b|RTX\s*20\d\d|RTX\s*A?[2345]000\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex OldCardPattern();

    [GeneratedRegex(@"GeForce|\b[GR]TX\b|Radeon\s+(?:RX|VII|Pro\s+W)|\bArc\b.*\b[AB]\d{3}\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex GamingCardPattern();
}
