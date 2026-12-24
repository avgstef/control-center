namespace avgstef.Core.Monitoring;

public enum AlertKind
{
    Cpu,
    Memory,
    LowDisk,
}

/// <summary>
/// Decides when a sustained high reading should raise an alert. A reading must stay above the threshold for
/// <see cref="SustainFor"/>, and the same alert is not repeated within <see cref="Cooldown"/>.
/// </summary>
public sealed class SustainedThreshold
{
    private DateTimeOffset? _aboveSince;
    private DateTimeOffset? _lastAlert;

    public SustainedThreshold(TimeSpan sustainFor, TimeSpan cooldown)
    {
        SustainFor = sustainFor;
        Cooldown = cooldown;
    }

    public TimeSpan SustainFor { get; }

    public TimeSpan Cooldown { get; }

    /// <summary>Feeds one reading; returns true when an alert should be raised now.</summary>
    public bool Observe(double value, double threshold, DateTimeOffset now)
    {
        if (value < threshold)
        {
            _aboveSince = null;
            return false;
        }

        _aboveSince ??= now;
        if (now - _aboveSince.Value < SustainFor)
        {
            return false;
        }

        if (_lastAlert is { } last && now - last < Cooldown)
        {
            return false;
        }

        _lastAlert = now;
        return true;
    }

    /// <summary>Starts counting again, but does not repeat an alert sooner.</summary>
    public void Interrupt() => _aboveSince = null;

    public void Reset()
    {
        _aboveSince = null;
        _lastAlert = null;
    }
}

/// <summary>Optional live readings that need extra sources (graphics load).</summary>
public interface IGpuLoadSource
{
    /// <summary>The busiest GPU's 3D engine load in percent, or null when Windows does not report it.</summary>
    double? Sample();
}
