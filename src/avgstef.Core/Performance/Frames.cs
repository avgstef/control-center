using System.Globalization;

namespace avgstef.Core.Performance;

/// <summary>Which part of Windows reported a picture. A program can appear in several; the first one counts.</summary>
public enum FrameSource
{
    Dxgi = 1,
    Direct3D9 = 2,
    Kernel = 3,
}

/// <param name="Time">Ticks of 100 ns.</param>
public readonly record struct FrameRecord(long Time, int Process, FrameSource Source);

/// <summary>Bytes one program sent and received since the last reading.</summary>
public readonly record struct TrafficRecord(int Process, long Sent, long Received);

/// <summary>Reads what Windows reports about pictures and network traffic. Needs administrator rights; nothing is loaded into a game.</summary>
public interface ISystemTrace
{
    /// <summary>Returns null on success or a readable reason.</summary>
    string? StartFrames();

    void StopFrames();

    IReadOnlyList<FrameRecord> ReadFrames();

    string? StartTraffic();

    void StopTraffic();

    IReadOnlyList<TrafficRecord> ReadTraffic();
}

/// <summary>How smooth a stretch of play was.</summary>
/// <param name="Average">Frames per second over the whole time.</param>
/// <param name="Low1">Frames per second of the slowest 1% of the pictures.</param>
/// <param name="Low01">Frames per second of the slowest 0.1%.</param>
/// <param name="Stutters">Pictures that took far longer than the ones around them.</param>
public sealed record FrameStatistics(int Frames, double Seconds, double Average, double Low1, double Low01, int Stutters, double Median)
{
    /// <summary>A pause this long is a loading screen or a menu, not a slow picture.</summary>
    public const double Pause = 1500;

    public static FrameStatistics? From(IReadOnlyList<double> milliseconds)
    {
        ArgumentNullException.ThrowIfNull(milliseconds);
        var times = milliseconds.Where(t => t > 0 && t < Pause).ToList();
        if (times.Count < 10)
        {
            return null;
        }

        var total = times.Sum();
        var sorted = times.Order().ToList();
        return new FrameStatistics(times.Count, total / 1000, times.Count * 1000 / total, Slowest(sorted, 0.01), Slowest(sorted, 0.001), CountStutters(times), sorted[sorted.Count / 2]);
    }

    private static double Slowest(List<double> sorted, double share)
    {
        var count = Math.Max(1, (int)Math.Round(sorted.Count * share));
        return 1000 / sorted.Skip(sorted.Count - count).Average();
    }

    private static int CountStutters(List<double> times)
    {
        const int around = 15;
        var stutters = 0;
        for (var i = 0; i < times.Count; i++)
        {
            if (times[i] < 12)
            {
                continue; // nobody sees a single picture this short
            }

            double sum = 0;
            var count = 0;
            for (var j = Math.Max(0, i - around); j <= Math.Min(times.Count - 1, i + around); j++)
            {
                if (j != i)
                {
                    sum += times[j];
                    count++;
                }
            }

            if (times[i] > 2.5 * sum / count)
            {
                stutters++;
            }
        }

        return stutters;
    }

    /// <summary>Frame rates over the time, averaged into the given number of points, for a graph.</summary>
    public static IReadOnlyList<double> Graph(IReadOnlyList<double> milliseconds, int points)
    {
        ArgumentNullException.ThrowIfNull(milliseconds);
        var times = milliseconds.Where(t => t > 0 && t < Pause).ToList();
        if (times.Count == 0 || points <= 0)
        {
            return [];
        }

        var slice = times.Sum() / points;
        var result = new List<double>(points);
        double time = 0;
        var count = 0;
        foreach (var t in times)
        {
            time += t;
            count++;
            if (time >= slice)
            {
                result.Add(Math.Round(count * 1000 / time, 1));
                time = 0;
                count = 0;
            }
        }

        return result;
    }
}

/// <summary>Turns the stream of pictures into frame rates per program.</summary>
/// <param name="seconds">How long pictures are remembered.</param>
public sealed class FrameCounter(double seconds = 10)
{
    private readonly long _window = (long)(seconds * TimeSpan.TicksPerSecond);
    private readonly Dictionary<(int Process, FrameSource Source), List<long>> _times = [];

    public void Add(IReadOnlyList<FrameRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        long newest = 0;
        foreach (var record in records)
        {
            if (!_times.TryGetValue((record.Process, record.Source), out var list))
            {
                _times[(record.Process, record.Source)] = list = [];
            }

            list.Add(record.Time);
            newest = Math.Max(newest, record.Time);
        }

        if (newest == 0)
        {
            return;
        }

        foreach (var (key, list) in _times.ToList())
        {
            // The parts of Windows report on their own threads, so the order can be off by a little.
            list.Sort();
            list.RemoveRange(0, list.TakeWhile(t => t < newest - _window).Count());
            if (list.Count == 0)
            {
                _times.Remove(key);
            }
        }
    }

    public void Clear() => _times.Clear();

    /// <summary>Times between the pictures of the last seconds, in milliseconds.</summary>
    public IReadOnlyList<double> FrameTimes(int process, double seconds)
    {
        var list = Best(process);
        if (list is null || list.Count < 2)
        {
            return [];
        }

        var from = list[^1] - (long)(seconds * TimeSpan.TicksPerSecond);
        var result = new List<double>();
        for (var i = 1; i < list.Count; i++)
        {
            if (list[i] >= from)
            {
                result.Add((list[i] - list[i - 1]) / (double)TimeSpan.TicksPerMillisecond);
            }
        }

        return result;
    }

    public double? FramesPerSecond(int process)
    {
        var times = FrameTimes(process, 1);
        var total = times.Sum();
        return times.Count < 2 || total <= 0 ? null : times.Count * 1000 / total;
    }

    /// <summary>The slowest 1% of the last seconds.</summary>
    public double? Low1(int process) => FrameStatistics.From(FrameTimes(process, 10))?.Low1;

    /// <summary>Programs that showed pictures lately, the busiest first.</summary>
    public IReadOnlyList<int> Processes => _times.GroupBy(t => t.Key.Process).OrderByDescending(g => g.Max(t => t.Value.Count)).Select(g => g.Key).ToList();

    private List<long>? Best(int process)
    {
        foreach (var source in Enum.GetValues<FrameSource>())
        {
            // A program can touch a library without using it for its pictures, so a few entries do not count.
            if (_times.TryGetValue((process, source), out var list) && list.Count >= 5)
            {
                return list;
            }
        }

        return null;
    }
}

/// <summary>One saved measurement.</summary>
public sealed class FrameRun
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Game { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public DateTimeOffset Taken { get; set; }

    public double Seconds { get; set; }

    public double Average { get; set; }

    public double Low1 { get; set; }

    public double Low01 { get; set; }

    public int Stutters { get; set; }

    public List<double> Graph { get; set; } = [];

    /// <summary>What was active: profile, power mode, refresh rate.</summary>
    public string Setup { get; set; } = string.Empty;

    public double? GraphicsLoad { get; set; }

    public double? GraphicsTemperature { get; set; }
}

/// <summary>Compares two measurements without promising more than they can show.</summary>
public static class FrameComparison
{
    /// <summary>Two runs of the same scene differ by about this much without any change to the PC.</summary>
    public const double Noise = 3;

    public static double Change(double before, double after) => before <= 0 ? 0 : (after - before) / before * 100;

    public static string Verdict(FrameRun before, FrameRun after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (!string.Equals(before.Game, after.Game, StringComparison.OrdinalIgnoreCase))
        {
            return "These are two different games, so the numbers cannot be compared.";
        }

        var average = Change(before.Average, after.Average);
        var low = Change(before.Low1, after.Low1);
        string Percent(double value) => Math.Abs(value).ToString("0", CultureInfo.CurrentCulture) + "%";
        var smooth = Math.Abs(low) < Noise * 2 ? null : low > 0 ? "smoother" : "less smooth";
        if (Math.Abs(average) < Noise)
        {
            return smooth is null
                ? "No real difference. Runs vary by about 3% on their own."
                : $"The same frame rate, but {smooth}: the slowest moments are {Percent(low)} {(low > 0 ? "faster" : "slower")}.";
        }

        var text = $"{Percent(average)} {(average > 0 ? "more" : "fewer")} frames";
        return smooth is null ? text + "." : (average > 0) == (low > 0) ? $"{text} and {smooth}." : $"{text}, but {smooth}.";
    }
}
