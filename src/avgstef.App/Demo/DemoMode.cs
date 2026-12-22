using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Modules.Gaming;

namespace avgstef.App.Demo;

/// <summary>
/// "avgstef.exe --demo" shows the app with invented games and a pretend 165 Hz display. It keeps its own temporary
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
    public static readonly string[] Names = ["Driftline", "Hollow Meridian", "Ninth Orchard", "Vantablock", "Coldwire", "Saltmarch", "Pale Circuit"];

    private static readonly GameLauncher[] Launchers =
        [GameLauncher.Steam, GameLauncher.Steam, GameLauncher.Epic, GameLauncher.Steam, GameLauncher.Xbox, GameLauncher.Gog, GameLauncher.Epic];

    public static IReadOnlyList<GameInfo> All { get; } = Names
        .Select((name, i) => new GameInfo($"demo:{i}", name, Launchers[i], @"C:\Demo\" + name, null, (12L + (i * 9)) << 30, null, null))
        .ToList();

    /// <summary>Invented sessions, so the reports, the playtime widget and "last played" have something to show.</summary>
    public static void AddSessions(GameSessionStore store, DateTimeOffset now)
    {
        if (store.All.Count > 0)
        {
            return;
        }

        (int Game, int DaysAgo, int Minutes, double Gpu, string Finding)[] sessions =
        [
            (6, 24, 35, 61, "Nothing held the game back."),
            (5, 20, 80, 74, "Nothing held the game back."),
            (3, 13, 125, 88, "Nothing held the game back."),
            (2, 8, 48, 57, "A frame limit held the game back."),
            (1, 4, 70, 91, "Smooth the whole way."),
            (0, 3, 55, 97, "The graphics card was the limit."),
            (1, 2, 190, 92, "Smooth the whole way."),
            (0, 1, 102, 97, "The graphics card was the limit."),
        ];
        foreach (var (game, days, minutes, gpu, finding) in sessions)
        {
            var started = now.Date.AddDays(-days).AddHours(20);
            var start = new DateTimeOffset(started, now.Offset);
            store.Add(new GameSessionReport
            {
                GameId = All[game].Id,
                GameName = All[game].Name,
                Started = start,
                Ended = start.AddMinutes(minutes),
                Samples = minutes * 20,
                CpuAverage = 48,
                CpuPeak = 81,
                GpuAverage = gpu,
                GpuPeak = 99,
                Findings = [finding],
            });
        }
    }
}

internal sealed class DemoLibraryScanner : IGameLibraryScanner
{
    public Task<IReadOnlyList<GameInfo>> ScanAsync(IReadOnlyList<CustomGame> custom, CancellationToken cancellationToken = default)
        => Task.FromResult(DemoGames.All);
}

/// <summary>A pretend 165 Hz display that starts at 60 Hz. Nothing reaches the real screen.</summary>
internal sealed class DemoDisplayService : IDisplayService
{
    private int _rate = 60;

    public IReadOnlyList<DisplayInfo> List()
        => [new DisplayInfo(@"\\.\DEMO1", "Demo display", true, 2560, 1440, _rate, [60, 100, 120, 144, 165], true, false, 10)];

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

    public void Sync(bool enabled)
    {
    }
}
