using System.Globalization;
using avgstef.Core.Formatting;

namespace avgstef.Core.Gaming;

/// <summary>What Windows and the connection say right before a match; null means unknown.</summary>
/// <param name="Received">Bytes per second that arrive while nothing should be loading.</param>
/// <param name="Loader">The program behind it, when Windows tells.</param>
/// <param name="Router">Answers of the router, which show the way through the own home.</param>
/// <param name="Internet">Answers from outside.</param>
public sealed record MatchFacts(
    bool? RestartWaiting,
    double? Received,
    string? Loader,
    IReadOnlyList<DisplayInfo> Displays,
    bool? MicrophoneMuted,
    long? SystemDriveFree,
    LatencyResult? Router,
    LatencyResult? Internet,
    bool? OnBattery);

/// <param name="Text">What is wrong, or null when it is fine.</param>
/// <param name="Target">Where it can be changed, or null.</param>
public sealed record MatchPoint(string Name, string? Text, string? Target = null, string Action = "Open")
{
    public bool IsFine => Text is null;
}

/// <summary>The check right before a match. It names only what spoils a match, so an empty list is the normal case.</summary>
public static class MatchCheck
{
    /// <summary>A megabyte a second is a download; a browser or a chat stays far below.</summary>
    private const double Loading = 1024 * 1024;

    public const string UnmuteMicrophone = "unmute";

    public static IReadOnlyList<MatchPoint> Look(MatchFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var points = new List<MatchPoint>();
        if (facts.RestartWaiting is { } waiting)
        {
            points.Add(new MatchPoint("Restart", waiting ? "Windows waits for a restart to finish an update. It can start it by itself; restart now rather than in the middle of a match." : null));
        }

        if (facts.Received is { } received)
        {
            points.Add(new MatchPoint("Downloads", received < Loading ? null
                : $"{facts.Loader ?? "Something"} is loading {ByteFormatter.Format((long)received)} a second.{(facts.Loader is null ? " Look at Steam, Epic, Windows Update and your browser." : string.Empty)}", Modules.ModuleIds.Network));
        }

        if (facts.Displays.Count > 0)
        {
            points.Add(new MatchPoint("Refresh rate", (facts.Displays.FirstOrDefault(d => d.IsPrimary) ?? facts.Displays[0]) is { IsBelowMaximum: true } slow
                ? $"Your main screen runs at {slow.CurrentRefreshRate} Hz and can do {slow.MaxRefreshRate} Hz." : null, Modules.ModuleSections.Display));
        }

        if (facts.MicrophoneMuted is { } muted)
        {
            points.Add(new MatchPoint("Microphone", muted ? "Your microphone is muted in Windows." : null, UnmuteMicrophone, "Unmute"));
        }

        if (facts.SystemDriveFree is { } free)
        {
            points.Add(new MatchPoint("Space on the Windows drive", free < 5L << 30 ? $"Only {ByteFormatter.Format(free)} are free. Games stutter or stop when it fills up." : null, Modules.ModuleIds.Maintenance));
        }

        if (Connection(facts) is { } connection)
        {
            points.Add(connection);
        }

        if (facts.OnBattery is { } battery)
        {
            points.Add(new MatchPoint("Power", battery ? "The PC runs on battery and is slower then. Plug the charger in." : null));
        }

        return points;
    }

    private static MatchPoint? Connection(MatchFacts facts)
    {
        if (facts.Internet is not { } internet)
        {
            return null;
        }

        const string name = "Connection";
        const string page = Modules.ModuleIds.Network;
        if (internet.Average is null)
        {
            return new MatchPoint(name, facts.Router?.Average is null ? "The internet does not answer, and neither does your router." : "Your router answers, but the internet does not.", page);
        }

        var lost = internet.Samples.Count(s => s is null);
        var atHome = facts.Router is { Average: not null } router && (router.Samples.Any(s => s is null) || router.Jitter > 8);
        var where = facts.Router?.Average is null ? string.Empty // many routers do not answer, which says nothing
            : atHome ? " It begins between the PC and your router: use a cable, or move closer to the Wi-Fi." : " Your own network is fine, so it comes from the line or the provider.";
        return lost > 0 ? new MatchPoint(name, $"{lost} of {internet.Samples.Count} packets got lost.{where}", page)
            : internet.Jitter > 15 ? new MatchPoint(name, $"The delay jumps by {internet.Jitter.Value.ToString("0", CultureInfo.CurrentCulture)} ms from packet to packet.{where}", page)
            : new MatchPoint(name, null, page);
    }

    public static string Summary(IReadOnlyList<MatchPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        return points.Count(p => !p.IsFine) switch
        {
            0 => "Ready. Have a good match!",
            1 => "One thing before you play",
            var count => $"{count.ToString(CultureInfo.CurrentCulture)} things before you play",
        };
    }
}

/// <param name="IsStrong">Anti-cheats are known to react to this kind of program. The others are usually tolerated.</param>
public sealed record WatchedProgram(string Name, string Reason, bool IsStrong);

/// <summary>What strict anti-cheats may dislike. The makers decide and change their rules, so this can only be advice.</summary>
public static class AntiCheat
{
    private static readonly (string Process, WatchedProgram Program)[] Programs =
    [
        ("cheatengine", new("Cheat Engine", "Changes the memory of games.", true)),
        ("processhacker", new("Process Hacker", "Looks into other programs with its own driver.", true)),
        ("systeminformer", new("System Informer", "Looks into other programs with its own driver.", true)),
        ("x64dbg", new("x64dbg", "A debugger.", true)), ("x32dbg", new("x32dbg", "A debugger.", true)), ("ollydbg", new("OllyDbg", "A debugger.", true)), ("windbg", new("WinDbg", "A debugger.", true)),
        ("ida64", new("IDA", "Takes programs apart.", true)), ("ida", new("IDA", "Takes programs apart.", true)), ("dnspy", new("dnSpy", "Takes programs apart.", true)), ("reclass", new("ReClass", "Reads the memory of other programs.", true)),
        ("httpdebugger", new("HTTP Debugger", "Reads the network traffic of other programs.", true)), ("fiddler", new("Fiddler", "Reads the network traffic of other programs.", true)),
        ("autohotkey", new("AutoHotkey", "Presses keys by itself. Many games forbid macros.", true)),
        ("rtss", new("RivaTuner Statistics Server", "Draws inside of games. Most games allow it, some do not.", false)),
        ("msiafterburner", new("MSI Afterburner", "Uses a driver for clocks and fans, and can change what avgstef sets.", false)),
        ("hwinfo64", new("HWiNFO", "Uses a driver to read sensors.", false)),
        ("openrgb", new("OpenRGB", "Uses a driver to reach lights on the mainboard.", false)),
        ("fancontrol", new("Fan Control", "Uses a driver to reach fans, and can work against avgstef.", false)),
        ("overwolf", new("Overwolf", "Draws inside of games. Allowed in many, not in all.", false)),
        ("wemod", new("WeMod", "Changes single-player games. Must be closed before you play online.", true)),
    ];

    /// <summary>Games that check the whole PC with a driver of their own.</summary>
    private static readonly string[] Strict =
    [
        "valorant", "league of legends", "fortnite", "rainbow six", "pubg", "escape from tarkov", "apex legends", "destiny 2", "rust", "battlefield", "call of duty", "the finals", "dead by daylight", "delta force",
        "marvel rivals", "ea sports fc", "genshin impact", "roblox", "faceit", "elden ring", "arma", "dayz", "hunt: showdown", "war thunder", "halo infinite", "new world", "lost ark", "arc raiders", "smite", "paladins",
    ];

    public static bool IsStrict(string game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Strict.Any(s => game.StartsWith(s, StringComparison.OrdinalIgnoreCase) || game.Contains(" " + s, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<WatchedProgram> Running(IEnumerable<RunningProcess> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);
        var names = processes.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return Programs.Where(p => names.Any(n => p.Process.Length <= 4 ? n.Equals(p.Process, StringComparison.OrdinalIgnoreCase) : n.StartsWith(p.Process, StringComparison.OrdinalIgnoreCase)))
            .Select(p => p.Program).DistinctBy(p => p.Name).OrderByDescending(p => p.IsStrong).ToList();
    }
}

/// <summary>A part of avgstef that steps back during a clean match.</summary>
public interface IMatchPausable
{
    bool IsPaused { get; set; }
}
