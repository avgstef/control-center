using System.Globalization;

namespace avgstef.Core.Gaming;

/// <summary>Says how a session compares with the earlier ones of the same game, but only when the difference is clear.</summary>
public static class SessionComparison
{
    /// <summary>Sessions shorter than this say more about the scene than about the PC.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromMinutes(5);

    private const int Fewest = 2;
    private const int Most = 5;

    /// <summary>Two evenings of the same game differ by more than two runs of the same scene.</summary>
    private const double Clear = 8;

    /// <param name="earlier">Newest first; other games are ignored.</param>
    /// <returns>One or two sentences, or null when nothing is clear.</returns>
    public static string? Explain(GameSessionReport now, IReadOnlyList<GameSessionReport> earlier)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(earlier);
        var before = earlier.Where(r => string.Equals(r.GameId, now.GameId, StringComparison.OrdinalIgnoreCase) && r.Started < now.Started && IsUsable(r)).Take(Most).ToList();
        if (!IsUsable(now) || before.Count < Fewest)
        {
            return null;
        }

        var average = Look(now.FpsAverage!.Value, before.Select(r => r.FpsAverage!.Value).ToList(), Clear);
        var low = Look(now.FpsLow1!.Value, before.Select(r => r.FpsLow1!.Value).ToList(), Clear * 2);
        string text;
        if (average is { } a)
        {
            text = string.Create(CultureInfo.CurrentCulture, $"{Math.Abs(a.Change):0}% {(a.Change > 0 ? "more" : "fewer")} frames than in the last {before.Count} sessions: {now.FpsAverage:0} instead of {a.Usual:0} per second.");
        }
        else if (low is { } l)
        {
            text = string.Create(CultureInfo.CurrentCulture, $"The usual frame rate, but the slowest moments are {Math.Abs(l.Change):0}% {(l.Change > 0 ? "faster" : "slower")} than in the last {before.Count} sessions.");
        }
        else
        {
            return null;
        }

        var different = Differences(now, before[0]);
        return different.Count == 0
            ? text + " Nothing avgstef keeps an eye on is different, so the part of the game you played, an update of it or a setting in it is the likely reason."
            : $"{text} Different this time: {string.Join(", ", different)}.";
    }

    public static bool IsUsable(GameSessionReport report)
        => report.FpsAverage is > 0 && report.FpsLow1 is > 0 && report.MeasuredSeconds >= Shortest.TotalSeconds;

    /// <summary>A change counts when it is larger than the given share and than what the earlier sessions differ among themselves.</summary>
    private static (double Change, double Usual)? Look(double now, List<double> before, double clear)
    {
        var usual = before.Average();
        var change = (now - usual) / usual * 100;
        var spread = before.Max(b => Math.Abs(b - usual)) / usual * 100;
        return Math.Abs(change) >= Math.Max(clear, spread * 1.5) ? (change, usual) : null;
    }

    /// <summary>What avgstef knows to be different from the session before. It is named as a difference, not as the cause.</summary>
    internal static List<string> Differences(GameSessionReport now, GameSessionReport before)
    {
        var list = new List<string>();
        void Compare(string what, string? then, string? today)
        {
            if (!string.IsNullOrWhiteSpace(then) && !string.IsNullOrWhiteSpace(today) && !string.Equals(then, today, StringComparison.OrdinalIgnoreCase))
            {
                list.Add($"{what} {today} instead of {then}");
            }
        }

        Compare("graphics driver", before.DriverVersion, now.DriverVersion);
        Compare("profile", before.Profile, now.Profile);
        Compare("screen at", before.Screen, now.Screen);
        Compare("Windows build", before.WindowsBuild, now.WindowsBuild);
        if (now.Boosted != before.Boosted)
        {
            list.Add(now.Boosted ? "Game Boost was on" : "Game Boost was off");
        }

        if (now.GpuTemperatureAverage - before.GpuTemperatureAverage >= 6)
        {
            list.Add(string.Create(CultureInfo.CurrentCulture, $"the graphics card was {now.GpuTemperatureAverage - before.GpuTemperatureAverage:0} °C warmer"));
        }

        if (now.CpuAverage - before.CpuAverage >= 15)
        {
            list.Add("the processor was busier");
        }

        return list;
    }
}

/// <summary>Driver versions the way people know them.</summary>
public static class DriverNames
{
    /// <summary>NVIDIA hides its own number in the last five digits: 32.0.15.9144 is 591.44.</summary>
    public static string? Friendly(string? card, string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var digits = version.Replace(".", string.Empty, StringComparison.Ordinal);
        return card?.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) == true && version.Count(c => c == '.') == 3 && digits.Length >= 6 && digits.All(char.IsAsciiDigit)
            ? $"{digits[^5..^2]}.{digits[^2..]}"
            : version;
    }
}
