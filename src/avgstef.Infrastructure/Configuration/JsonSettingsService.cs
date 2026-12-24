using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using avgstef.Core.Configuration;
using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Configuration;

/// <summary>
/// Stores <see cref="AppSettings"/> as indented JSON. Writes are atomic (temp file + rename),
/// invalid values are repaired, and an unreadable file is backed up rather than overwritten.
/// </summary>
public sealed class JsonSettingsService : ISettingsService, IDisposable
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths _paths;
    private readonly ILogger<JsonSettingsService> _logger;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile AppSettings _current = new();

    public JsonSettingsService(IAppPaths paths, ILogger<JsonSettingsService> logger, TimeProvider time)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public event EventHandler<AppSettings>? SettingsChanged;

    public AppSettings Current => _current.Clone();

    public string SettingsFilePath => _paths.SettingsFilePath;

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LoadCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _current = new AppSettings();
            _logger.LogError(ex, "Settings file {SettingsPath} could not be accessed; using defaults in memory", SettingsFilePath);
            return new SettingsLoadResult(SettingsLoadOutcome.UsingDefaultsFileUnreadable, [ex.Message], null);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var given = settings.Clone();
        return WriteAsync(() => given, cancellationToken);
    }

    public Task UpdateAsync(Action<AppSettings> change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        return WriteAsync(() =>
        {
            var newest = _current.Clone();
            change(newest);
            return newest;
        }, cancellationToken);
    }

    private async Task WriteAsync(Func<AppSettings> make, CancellationToken cancellationToken)
    {
        AppSettings copy;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            copy = make();
            AppSettingsValidator.Normalize(copy);
            copy.SchemaVersion = AppSettings.CurrentSchemaVersion;
            await WriteAtomicAsync(copy, cancellationToken).ConfigureAwait(false);
            _current = copy;
        }
        finally
        {
            _gate.Release();
        }

        _logger.LogInformation("Settings saved to {SettingsPath}", SettingsFilePath);
        SettingsChanged?.Invoke(this, copy.Clone());
    }

    public void Dispose() => _gate.Dispose();

    private async Task<SettingsLoadResult> LoadCoreAsync(CancellationToken cancellationToken)
    {
        _paths.EnsureDirectoriesExist();
        var path = SettingsFilePath;

        if (!File.Exists(path))
        {
            var defaults = new AppSettings();
            await WriteAtomicAsync(defaults, cancellationToken).ConfigureAwait(false);
            _current = defaults;
            _logger.LogInformation("Created default settings at {SettingsPath}", path);
            return new SettingsLoadResult(SettingsLoadOutcome.CreatedDefaults, [], null);
        }

        AppSettings? loaded = null;
        JsonException? parseError = null;
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true))
        {
            try
            {
                loaded = await JsonSerializer.DeserializeAsync<AppSettings>(stream, SerializerOptions, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                parseError = ex;
            }
        }

        if (loaded is null)
        {
            var backupPath = BackupUnreadableFile(path);
            var defaults = new AppSettings();
            await WriteAtomicAsync(defaults, cancellationToken).ConfigureAwait(false);
            _current = defaults;
            _logger.LogWarning(parseError, "Settings file {SettingsPath} was not valid and was moved to {BackupPath}", path, backupPath);
            var reason = parseError?.Message ?? "The settings file was empty.";
            return new SettingsLoadResult(SettingsLoadOutcome.RecoveredFromCorruptFile, [reason], backupPath);
        }

        var migrated = AppSettingsMigrator.Migrate(loaded);
        var issues = AppSettingsValidator.Normalize(loaded);
        _current = loaded;
        if (migrated)
        {
            _logger.LogInformation("Upgraded settings to schema {SchemaVersion}", loaded.SchemaVersion);
        }

        if (issues.Count == 0)
        {
            if (migrated)
            {
                await WriteAtomicAsync(loaded, cancellationToken).ConfigureAwait(false);
            }

            _logger.LogInformation("Loaded settings from {SettingsPath}", path);
            return new SettingsLoadResult(SettingsLoadOutcome.Loaded, [], null);
        }

        foreach (var issue in issues)
        {
            _logger.LogWarning("Settings correction: {SettingsIssue}", issue);
        }

        if (loaded.SchemaVersion <= AppSettings.CurrentSchemaVersion)
        {
            // Persist repairs so the warning is shown once. A file from a newer version is left untouched.
            await WriteAtomicAsync(loaded, cancellationToken).ConfigureAwait(false);
        }

        return new SettingsLoadResult(SettingsLoadOutcome.LoadedWithCorrections, issues, null);
    }

    private async Task WriteAtomicAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var path = SettingsFilePath;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = path + ".tmp";
        await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await JsonSerializer.SerializeAsync(stream, settings, SerializerOptions, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(tempPath, path, overwrite: true);
    }

    private string BackupUnreadableFile(string path)
    {
        var stamp = _time.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var backupPath = Path.Combine(Path.GetDirectoryName(path) ?? ".", $"settings.corrupt-{stamp}.json");
        File.Move(path, backupPath, overwrite: true);
        return backupPath;
    }
}
