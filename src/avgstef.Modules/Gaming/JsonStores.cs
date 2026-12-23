using avgstef.Core.Configuration;
using avgstef.Core.Performance;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Gaming;

/// <summary>One settings file. Readers get copies, so nothing changes without <see cref="Update"/>.</summary>
public abstract class JsonStore<T>
    where T : class, new()
{
    private readonly string _path;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private T? _current;

    protected JsonStore(IAppPaths paths, string file, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.ConfigurationDirectory, file);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler? Changed;

    public T Current
    {
        get
        {
            lock (_gate)
            {
                return Copy(Load());
            }
        }
    }

    /// <summary>Changes and saves. The change is kept for this run even when the file cannot be written.</summary>
    public void Update(Action<T> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var copy = Copy(Load());
            change(copy);
            Repair(copy);
            _current = copy;
            try
            {
                JsonFile.Write(_path, copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Could not save {File}", _path);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    protected abstract T Copy(T value);

    protected abstract void Repair(T value);

    private T Load()
    {
        if (_current is null)
        {
            _current = JsonFile.Read<T>(_path, _logger) ?? new T();
            Repair(_current);
        }

        return _current;
    }
}

/// <summary>Performance profiles in <c>performance.json</c>.</summary>
public sealed class PerformanceConfigStore(IAppPaths paths, ILogger<PerformanceConfigStore> logger) : JsonStore<PerformanceConfig>(paths, "performance.json", logger)
{
    protected override PerformanceConfig Copy(PerformanceConfig value) => value.Clone();

    protected override void Repair(PerformanceConfig value) => value.Normalize();
}

/// <summary>Saved measurements of the FPS test.</summary>
public sealed class FrameRuns
{
    public const int Most = 60;

    public List<FrameRun> Runs { get; set; } = [];
}

/// <summary>FPS measurements in <c>frame-runs.json</c>, newest first.</summary>
public sealed class FrameRunStore(IAppPaths paths, ILogger<FrameRunStore> logger) : JsonStore<FrameRuns>(paths, "frame-runs.json", logger)
{
    protected override FrameRuns Copy(FrameRuns value) => new() { Runs = [.. value.Runs] };

    protected override void Repair(FrameRuns value)
        => value.Runs = (value.Runs ?? []).Where(r => r is { Average: > 0 } && double.IsFinite(r.Average) && r.Graph is not null).OrderByDescending(r => r.Taken).Take(FrameRuns.Most).ToList();
}

/// <summary>The DNS servers that were set by hand before avgstef changed them.</summary>
public sealed class DnsBackup
{
    public string Adapter { get; set; } = string.Empty;

    public List<string> V4 { get; set; } = [];

    public List<string> V6 { get; set; } = [];
}

/// <summary>DNS choices in <c>network.json</c>.</summary>
public sealed class DnsBackupStore(IAppPaths paths, ILogger<DnsBackupStore> logger) : JsonStore<DnsBackup>(paths, "network.json", logger)
{
    protected override DnsBackup Copy(DnsBackup value) => new() { Adapter = value.Adapter, V4 = [.. value.V4], V6 = [.. value.V6] };

    protected override void Repair(DnsBackup value)
    {
        value.Adapter ??= string.Empty;
        value.V4 = (value.V4 ?? []).Where(a => System.Net.IPAddress.TryParse(a, out _)).ToList();
        value.V6 = (value.V6 ?? []).Where(a => System.Net.IPAddress.TryParse(a, out _)).ToList();
    }
}
