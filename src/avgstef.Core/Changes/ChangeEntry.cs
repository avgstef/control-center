using avgstef.Core.Formatting;

namespace avgstef.Core.Changes;

/// <summary>What kind of thing avgstef changed on this PC. Every kind has its own way back.</summary>
public enum ChangeKind
{
    Tweak,
    RemovedApp,
    WindowsLook,
    StartupApp,
    Dns,
}

/// <summary>One change avgstef made, with everything that is needed to name it and to find its original again.</summary>
public sealed class ChangeEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public ChangeKind Kind { get; set; }

    /// <summary>The id of the tweak, option, app or network adapter. It is only ever looked up, never run or written.</summary>
    public string Target { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>What it was and what it is now.</summary>
    public string Detail { get; set; } = string.Empty;

    /// <summary>The original, for the kinds that do not keep it themselves.</summary>
    public string? Before { get; set; }

    public DateTimeOffset At { get; set; }

    /// <summary>When it was put back, by whichever way.</summary>
    public DateTimeOffset? UndoneAt { get; set; }

    /// <summary>Goes back by itself at this time ("Try until tomorrow").</summary>
    public DateTimeOffset? Until { get; set; }

    public bool IsActive => UndoneAt is null;

    /// <summary>True when nothing that is shown differs. Every reading of the list makes new objects.</summary>
    public bool ShowsTheSameAs(ChangeEntry other)
        => other is not null && (Id, Kind, Name, Detail, At, UndoneAt, Until) == (other.Id, other.Kind, other.Name, other.Detail, other.At, other.UndoneAt, other.Until);

    public ChangeEntry Clone() => (ChangeEntry)MemberwiseClone();
}

/// <summary>All changes, newest first.</summary>
public sealed class ChangeHistory
{
    public const int Most = 600;

    public List<ChangeEntry> Entries { get; set; } = [];

    /// <summary>Repairs a damaged file and drops the oldest entries that are already undone. Active ones always stay.</summary>
    public void Normalize()
    {
        var all = (Entries ?? []).Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Target) && Enum.IsDefined(e.Kind)).DistinctBy(e => e.Id).OrderByDescending(e => e.At).ToList();
        var room = Math.Max(0, Most - all.Count(e => e.IsActive));
        var kept = all.Where(e => !e.IsActive).Take(room).ToHashSet();
        Entries = all.Where(e => e.IsActive || kept.Contains(e)).ToList();
        foreach (var entry in Entries)
        {
            entry.Name = string.IsNullOrWhiteSpace(entry.Name) ? entry.Target : entry.Name;
            entry.Detail ??= string.Empty;
        }
    }
}

/// <summary>When a trial ends.</summary>
public static class Trial
{
    /// <summary>Six in the morning, but never less than four hours away, so an evening that gets late is not cut short.</summary>
    public static DateTimeOffset EndFor(DateTimeOffset now)
    {
        var end = new DateTimeOffset(now.Date.AddHours(6), now.Offset);
        while (end - now < TimeSpan.FromHours(4))
        {
            end = end.AddDays(1);
        }

        return end;
    }

    public static string Summary(int count, DateTimeOffset until, DateTimeOffset now)
        => $"{Amount.Of(count, "change")} on trial. {Amount.Is(count, "It goes", "They go")} back by {Amount.Is(count, "itself", "themselves")} {(until.Date == now.Date ? "today" : "tomorrow")} at {until:HH:mm}.";
}
