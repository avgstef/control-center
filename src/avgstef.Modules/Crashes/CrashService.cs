using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using avgstef.Core.Crashes;
using avgstef.Core.Gaming;
using avgstef.Core.Software;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Crashes;

/// <param name="Around">What avgstef knows about that moment: the game, the profile, what was changed shortly before.</param>
/// <param name="Game">The game of the library it belongs to, or null.</param>
public sealed record ExplainedCrash(Crash Crash, IReadOnlyList<string> Around, string? Game)
{
    /// <summary>Crashes of the PC matter always; of the programs only the games are shown first.</summary>
    public bool IsImportant => Game is not null || Crash.Kind is not (CrashKind.Program or CrashKind.Hang);
}

/// <summary>Reads crashes from the Windows event log with Windows' own tool and adds what avgstef remembers of that time.</summary>
public sealed class CrashService
{
    public const int Days = 30;

    private static readonly TimeSpan Before = TimeSpan.FromDays(3);

    private readonly IProcessRunner _runner;
    private readonly GameSessionStore _sessions;
    private readonly Changes.ChangeHistoryStore _changes;
    private readonly PerformanceConfigStore _performance;
    private readonly ILogger<CrashService> _logger;

    public CrashService(IProcessRunner runner, GameSessionStore sessions, Changes.ChangeHistoryStore changes, PerformanceConfigStore performance, ILogger<CrashService> logger)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _changes = changes ?? throw new ArgumentNullException(nameof(changes));
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    private static string Query(string providers) => $"*[System[TimeCreated[timediff(@SystemTime) <= {(long)TimeSpan.FromDays(Days).TotalMilliseconds}] and ({providers})]]";

    /// <param name="games">The library, to tell games from other programs.</param>
    /// <exception cref="InvalidOperationException">Windows did not let avgstef read the log.</exception>
    public async Task<IReadOnlyList<ExplainedCrash>> ReadAsync(IReadOnlyList<GameInfo> games, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(games);
        var system = QueryAsync("System", Query("(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or (Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) or " +
            "(Provider[@Name='Display'] and EventID=4101) or (Provider[@Name='nvlddmkm'] and (EventID=13 or EventID=14 or EventID=153)) or Provider[@Name='Microsoft-Windows-WHEA-Logger']"), cancellationToken);
        var programs = QueryAsync("Application", Query("(Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002)"), cancellationToken);
        var events = (await Task.WhenAll(system, programs).ConfigureAwait(false)).SelectMany(e => e);
        return CrashReader.Read(events).Select(c => Explain(c, games)).ToList();
    }

    private async Task<IReadOnlyList<WindowsEvent>> QueryAsync(string log, string query, CancellationToken cancellationToken)
    {
        var tool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wevtutil.exe");
        var result = await _runner.RunAsync(tool, ["qe", log, "/q:" + query, "/f:xml", "/rd:true", "/c:400", "/e:Events"], null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            _logger.LogWarning("Reading the {Log} log failed with {Code}: {Error}", log, result.ExitCode, result.Error);
            throw new InvalidOperationException($"Windows did not open its {log} log. {result.Error.Trim()}");
        }

        return Parse(result.Output);
    }

    internal static IReadOnlyList<WindowsEvent> Parse(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return [];
        }

        // Programs write their own texts into the log, among them characters XML does not allow.
        var clean = new string(xml.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
        using var reader = XmlReader.Create(new StringReader(clean), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CheckCharacters = false });
        var list = new List<WindowsEvent>();
        foreach (var element in XDocument.Load(reader).Root?.Elements() ?? [])
        {
            var ns = element.Name.Namespace;
            var system = element.Element(ns + "System");
            if (system?.Element(ns + "Provider")?.Attribute("Name")?.Value is not { } source
                || !int.TryParse(system.Element(ns + "EventID")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || !DateTimeOffset.TryParse(system.Element(ns + "TimeCreated")?.Attribute("SystemTime")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
            {
                continue;
            }

            var data = element.Element(ns + "EventData")?.Elements(ns + "Data").Select(d => ((string?)d.Attribute("Name")?.Value, d.Value)).ToList() ?? [];
            list.Add(new WindowsEvent(source, id, at, data));
        }

        return list;
    }

    internal ExplainedCrash Explain(Crash crash, IReadOnlyList<GameInfo> games)
    {
        var around = new List<string>();
        var session = _sessions.All.FirstOrDefault(s => s.Started <= crash.At && crash.At <= s.Ended.AddMinutes(3));
        var game = games.FirstOrDefault(g => IsOf(crash, g))?.Name;
        if (session is not null)
        {
            // The PC only writes down its own end at the next start, so a session that was cut off is not matched here.
            around.Add($"{session.GameName} was running{(session.Profile is { } profile ? $" with the {profile} profile" : string.Empty)}.");
            if (session.GpuTemperaturePeak is >= 85)
            {
                around.Add($"The graphics card had reached {session.GpuTemperaturePeak.Value.ToString("0", CultureInfo.CurrentCulture)} °C.");
            }
        }

        var config = _performance.Current;
        if ((session?.Profile is { } name ? config.Profiles.FirstOrDefault(p => p.Name == name) : config.Current)?.Graphics.IsFaster == true)
        {
            around.Add(session is null ? "The profile in use now overclocks the graphics card." : "That profile overclocks the graphics card.");
        }

        if (DriverChange(crash.At) is { } driver)
        {
            around.Add(driver);
        }

        var changes = _changes.Current.Entries.Where(c => c.At <= crash.At && crash.At - c.At <= Before && (c.UndoneAt is null || c.UndoneAt > crash.At)).ToList();
        around.AddRange(changes.Take(3).Select(c => $"{When(crash.At - c.At)} avgstef changed: {c.Name}."));
        if (changes.Count > 3)
        {
            around.Add($"And {changes.Count - 3} more changes by avgstef in the three days before.");
        }

        return new ExplainedCrash(crash, around, game);
    }

    private static bool IsOf(Crash crash, GameInfo game)
        => crash.Program is { } program
            && (game.ProcessName is { } process && string.Equals(process + ".exe", program, StringComparison.OrdinalIgnoreCase)
                || game.ExecutablePath is { } exe && string.Equals(LastPart(exe), program, StringComparison.OrdinalIgnoreCase)
                || game.InstallPath.Length > 4 && crash.ProgramPath?.StartsWith(game.InstallPath.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) == true);

    private static string LastPart(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    /// <summary>The sessions remember the graphics driver, so a new one shortly before the crash can be named.</summary>
    private string? DriverChange(DateTimeOffset at)
    {
        var known = _sessions.All.Where(s => s.DriverVersion is not null && s.Started <= at).ToList();
        for (var i = 0; i + 1 < known.Count && at - known[i].Started <= Before; i++)
        {
            if (known[i].DriverVersion != known[i + 1].DriverVersion)
            {
                return $"The graphics driver was new: {known[i].DriverVersion} instead of {known[i + 1].DriverVersion}.";
            }
        }

        return null;
    }

    private static string When(TimeSpan before) => before.TotalHours < 1 ? "Less than an hour before," : before.TotalHours < 24 ? $"{Core.Formatting.Amount.Of((long)before.TotalHours, "hour")} before," : $"{Core.Formatting.Amount.Of((long)before.TotalDays, "day")} before,";
}

