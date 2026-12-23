using System.Globalization;
using avgstef.Core.Configuration;
using avgstef.Core.Debloat;
using avgstef.Core.Optimization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Persistence;

/// <summary>
/// Records system changes so they can be undone: original registry values for tweaks, and removed apps.
/// Stored in the same SQLite database as the software history (<c>%APPDATA%\avgstef\avgstef.db</c>).
/// </summary>
public sealed class SqliteChangeJournal : ITweakBackupStore, IAppRemovalStore, IDisposable
{
    private readonly string _connectionString;
    private readonly ILogger<SqliteChangeJournal> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public SqliteChangeJournal(IAppPaths paths, ILogger<SqliteChangeJournal> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        DatabasePath = Path.Combine(paths.ApplicationDataDirectory, SqliteOperationHistoryStore.DatabaseFileName);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = DatabasePath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
    }

    public string DatabasePath { get; }

    // ------------------------------------------------------------------ Tweak backups

    public async Task SaveAsync(IReadOnlyList<TweakBackupEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var e in entries)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO tweak_backups (tweak_id, hive, key_path, value_name, value_existed, value_type, value, created_key_root, saved_at)
                VALUES ($tweak, $hive, $key, $name, $existed, $type, $value, $root, $saved);
                """;
            command.Parameters.AddWithValue("$tweak", e.TweakId);
            command.Parameters.AddWithValue("$hive", e.Hive.ToString());
            command.Parameters.AddWithValue("$key", e.KeyPath);
            command.Parameters.AddWithValue("$name", e.ValueName);
            command.Parameters.AddWithValue("$existed", e.ValueExisted ? 1 : 0);
            command.Parameters.AddWithValue("$type", (object?)e.Type?.ToString() ?? DBNull.Value);
            command.Parameters.AddWithValue("$value", (object?)e.Value ?? DBNull.Value);
            command.Parameters.AddWithValue("$root", (object?)e.CreatedKeyRoot ?? DBNull.Value);
            command.Parameters.AddWithValue("$saved", e.SavedAt.ToString("O", CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TweakBackupEntry>> GetAsync(string tweakId, CancellationToken cancellationToken = default)
    {
        var results = new List<TweakBackupEntry>();
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT tweak_id, hive, key_path, value_name, value_existed, value_type, value, created_key_root, saved_at
            FROM tweak_backups WHERE tweak_id = $tweak ORDER BY id;
            """;
        command.Parameters.AddWithValue("$tweak", tweakId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadEntry(reader));
        }

        return results;
    }

    private static TweakBackupEntry ReadEntry(SqliteDataReader reader)
    {
        try
        {
            return new TweakBackupEntry(
                reader.GetString(0),
                Enum.Parse<RegistryHive>(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4) == 1,
                reader.IsDBNull(5) ? null : Enum.Parse<RegistryValueType>(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidCastException)
        {
            throw new InvalidOperationException("the backup file is damaged", ex);
        }
    }

    public async Task<IReadOnlyCollection<string>> GetTweakIdsWithBackupAsync(CancellationToken cancellationToken = default)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT tweak_id FROM tweak_backups;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    public async Task DeleteAsync(string tweakId, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM tweak_backups WHERE tweak_id = $tweak;";
        command.Parameters.AddWithValue("$tweak", tweakId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ App removals

    public async Task<long> AddAsync(AppRemovalRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO app_removals (timestamp, package_name, package_full_name, display_name, install_location, restored)
            VALUES ($ts, $name, $full, $display, $location, 0);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$ts", record.Timestamp.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$name", record.PackageName);
        command.Parameters.AddWithValue("$full", record.PackageFullName);
        command.Parameters.AddWithValue("$display", record.DisplayName);
        command.Parameters.AddWithValue("$location", (object?)record.InstallLocation ?? DBNull.Value);
        var id = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(id, CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<AppRemovalRecord>> GetRemovedAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<AppRemovalRecord>();
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, timestamp, package_name, package_full_name, display_name, install_location
            FROM app_removals WHERE restored = 0 ORDER BY id DESC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new AppRemovalRecord(
                reader.GetInt64(0),
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                false));
        }

        return results;
    }

    public async Task MarkRestoredAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE app_removals SET restored = 1 WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _initLock.Dispose();

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        if (!_initialized)
        {
            await _initLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!_initialized)
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = """
                        CREATE TABLE IF NOT EXISTS tweak_backups (
                            id               INTEGER PRIMARY KEY AUTOINCREMENT,
                            tweak_id         TEXT    NOT NULL,
                            hive             TEXT    NOT NULL,
                            key_path         TEXT    NOT NULL,
                            value_name       TEXT    NOT NULL,
                            value_existed    INTEGER NOT NULL,
                            value_type       TEXT    NULL,
                            value            TEXT    NULL,
                            created_key_root TEXT    NULL,
                            saved_at         TEXT    NOT NULL
                        );
                        CREATE INDEX IF NOT EXISTS ix_tweak_backups_tweak ON tweak_backups (tweak_id);
                        CREATE TABLE IF NOT EXISTS app_removals (
                            id                INTEGER PRIMARY KEY AUTOINCREMENT,
                            timestamp         TEXT    NOT NULL,
                            package_name      TEXT    NOT NULL,
                            package_full_name TEXT    NOT NULL,
                            display_name      TEXT    NOT NULL,
                            install_location  TEXT    NULL,
                            restored          INTEGER NOT NULL DEFAULT 0
                        );
                        """;
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    _initialized = true;
                    _logger.LogInformation("Change journal ready at {DatabasePath}", DatabasePath);
                }
            }
            finally
            {
                _initLock.Release();
            }
        }

        return connection;
    }
}
