using System.Globalization;
using avgstef.Core.Configuration;
using avgstef.Core.Software;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Persistence;

/// <summary>
/// Persists software operation history in <c>%APPDATA%\avgstef\avgstef.db</c> (SQLite).
/// The schema is created on first use. Connections are not pooled so the file is never held open between calls.
/// </summary>
public sealed class SqliteOperationHistoryStore : IOperationHistoryStore, IDisposable
{
    public const string DatabaseFileName = "avgstef.db";

    private readonly string _connectionString;
    private readonly ILogger<SqliteOperationHistoryStore> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public SqliteOperationHistoryStore(IAppPaths paths, ILogger<SqliteOperationHistoryStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        DatabasePath = Path.Combine(paths.ApplicationDataDirectory, DatabaseFileName);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    public string DatabasePath { get; }

    public async Task AddAsync(SoftwareOperationRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO software_operations (timestamp, kind, package_id, package_name, version, outcome, exit_code, message)
            VALUES ($timestamp, $kind, $packageId, $packageName, $version, $outcome, $exitCode, $message);
            """;
        command.Parameters.AddWithValue("$timestamp", record.Timestamp.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$kind", record.Kind.ToString());
        command.Parameters.AddWithValue("$packageId", record.PackageId);
        command.Parameters.AddWithValue("$packageName", record.PackageName);
        command.Parameters.AddWithValue("$version", (object?)record.Version ?? DBNull.Value);
        command.Parameters.AddWithValue("$outcome", record.Outcome.ToString());
        command.Parameters.AddWithValue("$exitCode", (object?)record.ExitCode ?? DBNull.Value);
        command.Parameters.AddWithValue("$message", record.Message);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SoftwareOperationRecord>> GetRecentAsync(int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        var results = new List<SoftwareOperationRecord>();
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, timestamp, kind, package_id, package_name, version, outcome, exit_code, message
            FROM software_operations ORDER BY id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Enum.TryParse<SoftwareOperationKind>(reader.GetString(2), out var kind)
                || !Enum.TryParse<OperationOutcome>(reader.GetString(6), out var outcome))
            {
                _logger.LogWarning("Skipped history row {HistoryRowId} with unknown values", reader.GetInt64(0));
                continue;
            }

            results.Add(new SoftwareOperationRecord(
                reader.GetInt64(0),
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                kind,
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                outcome,
                reader.IsDBNull(7) ? null : reader.GetInt32(7),
                reader.GetString(8)));
        }

        return results;
    }

    public void Dispose() => _initLock.Dispose();

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await EnsureSchemaAsync(connection, cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private async Task EnsureSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS software_operations (
                    id           INTEGER PRIMARY KEY AUTOINCREMENT,
                    timestamp    TEXT    NOT NULL,
                    kind         TEXT    NOT NULL,
                    package_id   TEXT    NOT NULL,
                    package_name TEXT    NOT NULL,
                    version      TEXT    NULL,
                    outcome      TEXT    NOT NULL,
                    exit_code    INTEGER NULL,
                    message      TEXT    NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_software_operations_package ON software_operations (package_id);
                """;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _initialized = true;
            _logger.LogInformation("Operation history database ready at {DatabasePath}", DatabasePath);
        }
        finally
        {
            _initLock.Release();
        }
    }
}
