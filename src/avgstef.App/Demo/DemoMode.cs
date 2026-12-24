using avgstef.App.Services;
using avgstef.Core.Changes;
using avgstef.Core.Crashes;
using avgstef.Modules.Crashes;
using avgstef.Core.Gaming;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;

namespace avgstef.App.Demo;

/// <summary>
/// "avgstef.exe --demo" shows the app with a sample library and a pretend 165 Hz display. It keeps its own temporary
/// settings and changes nothing on the PC. Without the switch none of this is used.
/// </summary>
public static class DemoMode
{
    public const string Argument = "--demo";

    public static bool IsOn { get; private set; }

    public static void TurnOn() => IsOn = true;
}

public static class DemoGames
{
    /// <summary>Well-known games, so the demo can show their real covers and trailers. None of them needs to be installed.</summary>
    private static readonly (string Id, string Name, GameLauncher Launcher, long Gigabytes)[] Sample =
    [
        ("steam:1245620", "ELDEN RING", GameLauncher.Steam, 48),
        ("epic:sample-fortnite", "Fortnite", GameLauncher.Epic, 34),
        ("riot:sample-valorant", "VALORANT", GameLauncher.Riot, 38),
        ("steam:1091500", "Cyberpunk 2077", GameLauncher.Steam, 92),
        ("riot:sample-league", "League of Legends", GameLauncher.Riot, 22),
        ("epic:sample-rocket", "Rocket League", GameLauncher.Epic, 26),
        ("steam:1551360", "Forza Horizon 5", GameLauncher.Steam, 128),
        ("steam:730", "Counter-Strike 2", GameLauncher.Steam, 58),
    ];

    public static IReadOnlyList<GameInfo> All { get; } = Sample
        .Select(g => new GameInfo(g.Id, g.Name, g.Launcher, @"C:\Demo\" + g.Name.Replace(":", string.Empty, StringComparison.Ordinal), null, g.Gigabytes << 30, null, null))
        .ToList();

    /// <summary>Sample sessions, so the reports, the playtime widget and "last played" have something to show.</summary>
    public static void AddSessions(GameSessionStore store, DateTimeOffset now)
    {
        var games = Film.IsOn ? FilmGames.All : All;
        if (store.All.Count > 0)
        {
            return;
        }

        (int Game, int DaysAgo, int Minutes, double Gpu, string Finding)[] sessions =
        [
            (0, 11, 64, 96, "The graphics card was the limit."),
            (0, 7, 88, 97, "The graphics card was the limit."),
            (7, 24, 35, 61, "Nothing held the game back."),
            (6, 20, 80, 74, "Nothing held the game back."),
            (5, 13, 125, 88, "Nothing held the game back."),
            (4, 8, 48, 57, "A frame limit held the game back."),
            (3, 5, 40, 95, "The graphics card was the limit."),
            (2, 4, 70, 71, "Smooth the whole way."),
            (0, 3, 55, 97, "The graphics card was the limit."),
            (1, 2, 190, 92, "Smooth the whole way."),
            (0, 1, 102, 97, "The graphics card was the limit."),
        ];
        foreach (var (sample, days, minutes, gpu, finding) in sessions.OrderByDescending(s => s.DaysAgo))
        {
            var game = sample % games.Count;
            var started = now.Date.AddDays(-days).AddHours(20);
            var start = new DateTimeOffset(started, now.Offset);
            var latest = game == 0 && days == 1;
            var average = game == 0 ? latest ? 51.0 : 58 + (days % 3) : 90 + (game * 11);
            // The game in the film is an old and light one.
            average = Film.IsOn && game == 0 ? Math.Round(average * 2.4) : average;
            var report = new GameSessionReport
            {
                GameId = games[game].Id,
                GameName = games[game].Name,
                Started = start,
                Ended = start.AddMinutes(minutes),
                Samples = minutes * 20,
                CpuAverage = 48,
                CpuPeak = 81,
                GpuAverage = gpu,
                GpuPeak = 99,
                Findings = [finding],
                FpsAverage = average,
                FpsLow1 = Math.Round(average * (latest ? 0.6 : 0.74)),
                StuttersPerMinute = latest ? 1.4 : 0.2,
                MeasuredSeconds = minutes * 55,
                DriverVersion = latest ? "591.44" : "581.80",
                Profile = "Standard",
                Screen = "2560 × 1440 at 165 Hz",
                WindowsBuild = "26200.7462",
            };
            report.Comparison = SessionComparison.Explain(report, store.All);
            store.Add(report);
        }
    }
}

/// <summary>Sample changes for the list in Care.</summary>
internal static class DemoChanges
{
    public static IReadOnlyList<ChangeEntry> All(DateTimeOffset now)
    {
        ChangeEntry One(ChangeKind kind, string name, string detail, double hoursAgo, bool trial = false, bool undone = false) => new()
        {
            Kind = kind,
            Target = name,
            Name = name,
            Detail = detail,
            At = now.AddHours(-hoursAgo),
            Until = trial ? Trial.EndFor(now) : null,
            UndoneAt = undone ? now.AddHours(-hoursAgo + 1) : null,
        };

        return
        [
            One(ChangeKind.Tweak, "Hardware-accelerated GPU scheduling", "GPU & graphics: was not set, now 2", 0.4, trial: true),
            One(ChangeKind.Tweak, "Turn off mouse acceleration", "Input: 3 values", 0.41, trial: true),
            One(ChangeKind.Dns, "DNS of Ethernet", "Was your router, now Cloudflare", 26),
            One(ChangeKind.StartupApp, "Spotify", "Was started with Windows, now does not", 26.2),
            One(ChangeKind.StartupApp, "Teams", "Was started with Windows, now does not", 26.3, undone: true),
            One(ChangeKind.RemovedApp, "Solitaire Collection", "Preinstalled app, removed", 290),
            One(ChangeKind.WindowsLook, "Taskbar alignment", "Was centre, now left", 291),
        ];
    }
}

/// <summary>Sample crashes for the page in Care.</summary>
internal static class DemoCrashes
{
    private static readonly string Game = Film.IsOn ? "Red Eclipse" : "ELDEN RING";

    public static IReadOnlyList<ExplainedCrash> All(DateTimeOffset now) =>
    [
        new(new Crash(CrashKind.Program, now.AddDays(-1).AddHours(-2), Film.IsOn ? "redeclipse crashed" : "eldenring crashed", ["The connection to the graphics card was lost. Code 0x887A0005.", "It happened in nvwgf2umx.dll, which belongs to NVIDIA’s graphics driver."], [Suspect.GraphicsDriver, Suspect.Power], Film.IsOn ? "redeclipse.exe" : "eldenring.exe"),
            [$"{Game} was running with the Fast profile.", "The graphics driver was new: 591.44 instead of 581.80.", "3 hours before, avgstef changed: Hardware-accelerated GPU scheduling."], Game),
        new(new Crash(CrashKind.SuddenEnd, now.AddDays(-6), "The PC went off without a warning", ["Windows was not shut down, and it could not write down a reason. This also happens after a power cut or when the PC froze completely."], [Suspect.Power, Suspect.Processor]), [], null),
        new(new Crash(CrashKind.Program, now.AddDays(-9), "notepad crashed", ["The program used memory that does not belong to it. Code 0xC0000005."], [], "notepad.exe"), [], null),
    ];
}

internal sealed class DemoLibraryScanner : IGameLibraryScanner
{
    public Task<IReadOnlyList<GameInfo>> ScanAsync(IReadOnlyList<CustomGame> custom, CancellationToken cancellationToken = default)
        => Task.FromResult(Film.IsOn ? FilmGames.All : DemoGames.All);
}

/// <summary>A pretend 165 Hz display that starts at 60 Hz. Nothing reaches the real screen.</summary>
internal sealed class DemoDisplayService : IDisplayService
{
    private int _rate = 60;

    public IReadOnlyList<DisplayInfo> List()
        => [new DisplayInfo(@"\\.\DEMO1", Film.IsOn ? "Main screen" : "Demo display", true, 2560, 1440, _rate, [60, 100, 120, 144, 165], true, false, 10)];

    public GameSettingsResult SetRefreshRate(string deviceName, int refreshRate)
    {
        _rate = refreshRate;
        return new GameSettingsResult(true, $"Now running at {refreshRate} Hz.");
    }

    public GameSettingsResult SetTemporaryRefreshRate(string deviceName, int refreshRate) => SetRefreshRate(deviceName, refreshRate);
}

/// <summary>The demo never adds itself to the programs that start with Windows.</summary>
internal sealed class DemoStartupRegistration : IStartupRegistration
{
    public bool IsSupported => false;

    public bool CanStartElevated => true;

    public bool StartsElevated { get; private set; }

    public Task<Core.Results.OperationResult> SetElevatedAsync(bool on)
    {
        StartsElevated = on;
        return Task.FromResult(Core.Results.OperationResult.Success("The demo changes nothing."));
    }

    public void Sync(bool enabled)
    {
    }
}

/// <summary>Remembers the choice without changing Windows.</summary>
internal sealed class DemoPowerMode : IPowerModeSwitcher
{
    private PowerMode _mode = PowerMode.Balanced;

    public PowerMode? Read() => _mode;

    public bool Set(PowerMode mode)
    {
        _mode = mode;
        return true;
    }

    public void KeepAwake(bool on)
    {
    }
}
