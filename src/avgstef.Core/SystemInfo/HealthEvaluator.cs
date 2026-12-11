using System.Globalization;

namespace avgstef.Core.SystemInfo;

public enum HealthLevel
{
    Healthy,
    Attention,
}

public sealed record HealthSummary(HealthLevel Level, IReadOnlyList<string> Findings);

/// <summary>
/// Turns the metrics avgstef currently measures into a plain-language status.
/// It only reports on what was actually measured; it never guesses about unmeasured components.
/// </summary>
public static class HealthEvaluator
{
    public const double HighMemoryPercent = 90;
    public const double LowDiskFreePercent = 10;

    public static HealthSummary Evaluate(MemoryStatus? memory, IReadOnlyList<DriveSnapshot> drives)
    {
        ArgumentNullException.ThrowIfNull(drives);
        var findings = new List<string>();

        if (memory is not null && memory.UsagePercent >= HighMemoryPercent)
        {
            findings.Add(string.Create(CultureInfo.CurrentCulture, $"Memory usage is at {memory.UsagePercent:0}%."));
        }

        foreach (var drive in drives)
        {
            if (drive.TotalBytes > 0 && drive.FreePercent < LowDiskFreePercent)
            {
                findings.Add(string.Create(CultureInfo.CurrentCulture,
                    $"Drive {drive.RootPath.TrimEnd('\\')} has only {drive.FreePercent:0.#}% free space."));
            }
        }

        return new HealthSummary(findings.Count == 0 ? HealthLevel.Healthy : HealthLevel.Attention, findings);
    }
}
