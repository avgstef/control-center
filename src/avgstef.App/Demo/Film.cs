using System.IO;
using avgstef.Core.Gaming;
using avgstef.Core.Monitoring;
using avgstef.Core.Performance;
using avgstef.Core.SystemInfo;

namespace avgstef.App.Demo;

/// <summary>
/// What the demo hardware reports while avgstef films itself ("avgstef.exe --film folder"). Time stands still between two
/// pictures, so the recording is smooth on any PC. Without the switch none of this is used.
/// </summary>
internal static class Film
{
    public static bool IsOn { get; set; }

    /// <summary>
    /// How much slower than in real life everything runs while it is filmed. A picture takes longer to make than to show, and
    /// this gives it the time. 1 when nothing is filmed.
    /// </summary>
    public static double Slower { get; set; } = 1;

    /// <summary>A waiting time as long as it looks in the film.</summary>
    public static TimeSpan Time(TimeSpan time) => time * Slower;

    /// <summary>The time in the film.</summary>
    public static DateTimeOffset Now { get; set; } = new(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);

    public static GraphicsReading? Card { get; set; }

    /// <summary>The apps that use the most on the PC in the film.</summary>
    public static IReadOnlyList<Services.AppUsage> Apps { get; } =
    [
        new("chrome", "Google Chrome", 3.4, 1_482L << 20, true),
        new("steam", "Steam", 1.1, 612L << 20, true),
        new("Discord", "Discord", 0.8, 498L << 20, true),
        new("dwm", "Desktop Window Manager", 1.6, 214L << 20, false),
        new("explorer", "Windows Explorer", 0.4, 188L << 20, false),
        new("Spotify", "Spotify", 0.3, 176L << 20, true),
    ];

    /// <summary>Progress of the pretend graphics card test, 0…1.</summary>
    public static double Stress { get; set; }
}

internal sealed class FilmTime : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => Film.Now;
}

/// <summary>Three free games whose pictures may be shown in a video. The files come from marketing/showcase.</summary>
internal static class FilmGames
{
    private static readonly string Folder = Environment.GetEnvironmentVariable("AVGSTEF_FILM_ART") ?? string.Empty;

    public static IReadOnlyList<GameInfo> All { get; } =
    [
        Game("redeclipse", "Red Eclipse", 2),
        Game("supertuxkart", "SuperTuxKart", 1),
        Game("warzone2100", "Warzone 2100", 1),
    ];

    private static GameInfo Game(string file, string name, long gigabytes)
        => new("film:" + file, name, GameLauncher.Custom, @"C:\Games\" + name, $@"C:\Games\{name}\{file}.exe", gigabytes << 30, null, null, Path.Combine(Folder, file + "-cover.jpg"), Path.Combine(Folder, file + "-hero.jpg"));
}

/// <summary>Calm readings for the film. The machine that films is busy with filming, and that is nothing to show.</summary>
internal sealed class FilmReadings : IPerformanceSource, IGpuLoadSource, IGpuTemperatureSource
{
    private int _step;

    PerformanceSample IPerformanceSource.Sample()
    {
        var wave = Math.Sin(++_step / 2.3);
        const ulong gigabyte = 1UL << 30;
        return new PerformanceSample(Film.Now, 14 + (5 * wave), new MemoryStatus(32 * gigabyte, (ulong)((20.6 + (0.2 * wave)) * gigabyte)), new NetworkThroughput(420_000 + (90_000 * wave), 38_000), BatteryStatus.NoBattery);
    }

    double? IGpuLoadSource.Sample() => 9 + (4 * Math.Sin(_step / 1.7));

    double? IGpuTemperatureSource.Sample() => 44;
}
