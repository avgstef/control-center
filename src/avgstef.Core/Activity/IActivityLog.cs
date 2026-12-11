namespace avgstef.Core.Activity;

public enum ActivitySeverity
{
    Info,
    Success,
    Warning,
    Error,
}

public sealed record ActivityEntry(DateTimeOffset Timestamp, ActivitySeverity Severity, string Title, string? Detail);

/// <summary>
/// A record of what avgstef did, shown as "Recent activity". In Phase 1 it lives in memory and in the log file;
/// persistent history moves to SQLite when operations that change the system arrive.
/// </summary>
public interface IActivityLog
{
    /// <summary>Raised after an entry is recorded. May be raised on any thread.</summary>
    event EventHandler<ActivityEntry>? EntryRecorded;

    void Record(ActivitySeverity severity, string title, string? detail = null);

    /// <summary>Newest entries first.</summary>
    IReadOnlyList<ActivityEntry> GetRecent(int maxCount);
}
