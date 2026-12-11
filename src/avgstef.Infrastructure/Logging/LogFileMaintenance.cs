using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Logging;

public static class LogFileMaintenance
{
    /// <summary>Deletes avgstef log files last written before the retention window. Returns how many were removed.</summary>
    public static int DeleteExpiredLogs(string directory, int retentionDays, DateTimeOffset now, ILogger? logger = null)
    {
        if (retentionDays < 1 || !Directory.Exists(directory))
        {
            return 0;
        }

        var cutoff = now.UtcDateTime.AddDays(-retentionDays);
        var deleted = 0;
        foreach (var file in Directory.EnumerateFiles(directory, JsonLinesFileLoggerProvider.FilePrefix + "*.log"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                    deleted++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger?.LogWarning(ex, "Could not delete expired log file {LogFile}", file);
            }
        }

        if (deleted > 0)
        {
            logger?.LogInformation("Deleted {DeletedLogCount} log files older than {RetentionDays} days", deleted, retentionDays);
        }

        return deleted;
    }
}
