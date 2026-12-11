namespace avgstef.Core.Updates;

public enum WindowsUpdateKind
{
    Software,
    Driver,
}

/// <summary>An update Windows Update offers but has not installed. avgstef lists these; Windows Update installs them.</summary>
public sealed record WindowsUpdateItem(
    string Title,
    WindowsUpdateKind Kind,
    string? Severity,
    long MaxDownloadBytes,
    IReadOnlyList<string> KbArticles,
    IReadOnlyList<string> Categories,
    bool MayRequireRestart,
    bool IsDownloaded)
{
    public bool IsSecurity => Categories.Any(c => c.Contains("Security", StringComparison.OrdinalIgnoreCase))
        || !string.IsNullOrEmpty(Severity);
}

public sealed record WindowsUpdateScan(IReadOnlyList<WindowsUpdateItem> Updates, DateTimeOffset CheckedAt);

public enum UpdateHistoryResult
{
    InProgress,
    Succeeded,
    SucceededWithErrors,
    Failed,
    Aborted,
    Unknown,
}

public sealed record UpdateHistoryEntry(DateTimeOffset Date, string Title, UpdateHistoryResult Result, bool IsUninstall);

/// <summary>Read-only access to Windows Update: what is pending, what was installed, and whether a restart is pending.</summary>
public interface IWindowsUpdateClient
{
    Task<WindowsUpdateScan> SearchAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UpdateHistoryEntry>> GetHistoryAsync(int maxCount, CancellationToken cancellationToken = default);

    /// <summary>True when Windows says a restart is needed to finish installing updates.</summary>
    bool IsRestartPending();
}

public enum SoftwareUpdateMode
{
    /// <summary>Check on schedule and notify; never install on its own.</summary>
    Notify,

    /// <summary>Install non-pinned software updates during the maintenance window, on mains power.</summary>
    InstallInWindow,
}

public static class UpdateSchedule
{
    public static readonly IReadOnlyList<int> IntervalChoices = [0, 6, 12, 24, 168];

    public static bool IsDue(DateTimeOffset? lastCheck, int intervalHours, DateTimeOffset now)
        => intervalHours > 0 && (lastCheck is null || now - lastCheck.Value >= TimeSpan.FromHours(intervalHours));

    /// <summary>True when <paramref name="hour"/> falls inside [start, end), wrapping past midnight when end &lt; start.</summary>
    public static bool IsInWindow(int startHour, int endHour, int hour)
    {
        if (startHour == endHour)
        {
            return false;
        }

        return startHour < endHour
            ? hour >= startHour && hour < endHour
            : hour >= startHour || hour < endHour;
    }

    /// <summary>Pinned package ids are never updated automatically or by "Update all".</summary>
    public static bool IsPinned(IEnumerable<string> pinned, string packageId)
        => pinned.Any(p => string.Equals(p, packageId, StringComparison.OrdinalIgnoreCase));
}
