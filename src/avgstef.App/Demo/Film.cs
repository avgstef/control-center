using avgstef.Core.Performance;

namespace avgstef.App.Demo;

/// <summary>
/// What the demo hardware reports while avgstef films itself ("avgstef.exe --film folder"). Time stands still between two
/// pictures, so the recording is smooth on any PC. Without the switch none of this is used.
/// </summary>
internal static class Film
{
    public static bool IsOn { get; set; }

    /// <summary>The time in the film.</summary>
    public static DateTimeOffset Now { get; set; } = new(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);

    public static GraphicsReading? Card { get; set; }

    /// <summary>Progress of the pretend graphics card test, 0…1.</summary>
    public static double Stress { get; set; }
}

internal sealed class FilmTime : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => Film.Now;
}
