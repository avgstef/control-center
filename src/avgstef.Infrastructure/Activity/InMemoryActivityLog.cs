using avgstef.Core.Activity;
using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Activity;

/// <summary>Thread-safe in-memory activity history. Every entry is also written to the structured log.</summary>
public sealed class InMemoryActivityLog : IActivityLog
{
    public const int Capacity = 200;

    private readonly ILogger<InMemoryActivityLog> _logger;
    private readonly TimeProvider _time;
    private readonly List<ActivityEntry> _entries = [];
    private readonly object _sync = new();

    public InMemoryActivityLog(ILogger<InMemoryActivityLog> logger, TimeProvider time)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public event EventHandler<ActivityEntry>? EntryRecorded;

    public void Record(ActivitySeverity severity, string title, string? detail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var entry = new ActivityEntry(_time.GetLocalNow(), severity, title, detail);

        lock (_sync)
        {
            _entries.Add(entry);
            if (_entries.Count > Capacity)
            {
                _entries.RemoveAt(0);
            }
        }

        var level = severity switch
        {
            ActivitySeverity.Error => LogLevel.Error,
            ActivitySeverity.Warning => LogLevel.Warning,
            _ => LogLevel.Information,
        };
        _logger.Log(level, "Activity [{ActivitySeverity}] {ActivityTitle}: {ActivityDetail}", severity, title, detail ?? string.Empty);

        EntryRecorded?.Invoke(this, entry);
    }

    public IReadOnlyList<ActivityEntry> GetRecent(int maxCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxCount);
        lock (_sync)
        {
            return _entries.AsEnumerable().Reverse().Take(maxCount).ToList();
        }
    }
}
