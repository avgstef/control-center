using System.Text.Json;
using System.Text.Json.Serialization;
using avgstef.Core.Configuration;
using avgstef.Core.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Gaming;

/// <summary>Small JSON files for gaming data, written atomically (temporary file, then replace) so a crash never leaves half a file.</summary>
internal static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static T? Read<T>(string path, ILogger logger)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            logger.LogWarning(ex, "Could not read {File}; using defaults", path);
            return null;
        }
    }

    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>Gaming options in <c>%LOCALAPPDATA%\avgstef\gaming.json</c>.</summary>
public sealed class GamingConfigStore
{
    private readonly string _path;
    private readonly ILogger<GamingConfigStore> _logger;
    private readonly object _gate = new();
    private GamingConfig? _current;

    public GamingConfigStore(IAppPaths paths, ILogger<GamingConfigStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.ConfigurationDirectory, "gaming.json");
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler? Changed;

    /// <summary>A copy of the current options; change it and pass it to <see cref="Save"/>.</summary>
    public GamingConfig Current
    {
        get
        {
            lock (_gate)
            {
                if (_current is null)
                {
                    _current = JsonFile.Read<GamingConfig>(_path, _logger) ?? new GamingConfig();
                    _current.Normalize();
                }

                return _current.Clone();
            }
        }
    }

    public bool Save(GamingConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var copy = config.Clone();
        copy.Normalize();
        try
        {
            lock (_gate)
            {
                JsonFile.Write(_path, copy);
                _current = copy;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not save gaming options");
            return false;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}

/// <summary>The last game session reports, in <c>%APPDATA%\avgstef\game-sessions.json</c>.</summary>
public sealed class GameSessionStore
{
    public const int MaxReports = 50;

    private readonly string _path;
    private readonly ILogger<GameSessionStore> _logger;
    private readonly object _gate = new();
    private List<GameSessionReport>? _reports;

    public GameSessionStore(IAppPaths paths, ILogger<GameSessionStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.ApplicationDataDirectory, "game-sessions.json");
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler<GameSessionReport>? Added;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<GameSessionReport> All
    {
        get
        {
            lock (_gate)
            {
                return [.. Load()];
            }
        }
    }

    public void Add(GameSessionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_gate)
        {
            var reports = Load();
            reports.Insert(0, report);
            if (reports.Count > MaxReports)
            {
                reports.RemoveRange(MaxReports, reports.Count - MaxReports);
            }

            try
            {
                JsonFile.Write(_path, reports);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Could not save the session report");
            }
        }

        Added?.Invoke(this, report);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _reports = [];
            try
            {
                JsonFile.Write(_path, _reports);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Could not clear session reports");
            }
        }
    }

    private List<GameSessionReport> Load()
        => _reports ??= (JsonFile.Read<List<GameSessionReport>>(_path, _logger) ?? [])
            .Where(r => r is not null && r.Ended >= r.Started)
            .OrderByDescending(r => r.Started)
            .Take(MaxReports)
            .ToList();
}

/// <summary>What Game Boost changed, saved while a boost is active so it can be put back after a crash or power loss.</summary>
public sealed class BoostState
{
    public string GameName { get; set; } = string.Empty;

    public DateTimeOffset Started { get; set; }

    public Guid? PreviousPowerPlan { get; set; }

    /// <summary>Windows Update pause values before the boost; a null value means it was not set.</summary>
    public Dictionary<string, string?>? PreviousPauseValues { get; set; }
}

public sealed class BoostStateStore
{
    private readonly string _path;
    private readonly ILogger<BoostStateStore> _logger;

    public BoostStateStore(IAppPaths paths, ILogger<BoostStateStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.ConfigurationDirectory, "game-boost-state.json");
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public BoostState? Load() => JsonFile.Read<BoostState>(_path, _logger);

    public void Save(BoostState state)
    {
        try
        {
            JsonFile.Write(_path, state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not save the Game Boost state");
        }
    }

    public void Clear()
    {
        try
        {
            File.Delete(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete the Game Boost state file");
        }
    }
}
