namespace avgstef.Core.SystemInfo;

/// <summary>Cumulative system CPU times, in 100-nanosecond units, as returned by GetSystemTimes.</summary>
public readonly record struct CpuTimes(ulong Idle, ulong Kernel, ulong User);

public static class CpuUsageCalculator
{
    /// <summary>
    /// Computes CPU utilisation between two readings. Kernel time includes idle time on Windows.
    /// Returns null when the readings cannot produce a meaningful value.
    /// </summary>
    public static double? Compute(CpuTimes previous, CpuTimes current)
    {
        if (current.Idle < previous.Idle || current.Kernel < previous.Kernel || current.User < previous.User)
        {
            return null;
        }

        var idle = current.Idle - previous.Idle;
        var total = (current.Kernel - previous.Kernel) + (current.User - previous.User);
        if (total == 0 || idle > total)
        {
            return null;
        }

        var usage = (total - idle) * 100.0 / total;
        return Math.Clamp(usage, 0, 100);
    }
}

/// <summary>Cumulative network byte counters and the <see cref="System.Diagnostics.Stopwatch"/> timestamp they were read at.</summary>
public readonly record struct NetworkCounters(long BytesReceived, long BytesSent, long Timestamp);

public static class NetworkRateCalculator
{
    /// <summary>Returns bytes per second between two readings, or null when counters reset or time did not advance.</summary>
    public static NetworkThroughput? Compute(NetworkCounters previous, NetworkCounters current, long timestampFrequency)
    {
        if (timestampFrequency <= 0)
        {
            return null;
        }

        var elapsedSeconds = (current.Timestamp - previous.Timestamp) / (double)timestampFrequency;
        if (elapsedSeconds <= 0)
        {
            return null;
        }

        var received = current.BytesReceived - previous.BytesReceived;
        var sent = current.BytesSent - previous.BytesSent;
        if (received < 0 || sent < 0)
        {
            return null;
        }

        return new NetworkThroughput(received / elapsedSeconds, sent / elapsedSeconds);
    }
}
