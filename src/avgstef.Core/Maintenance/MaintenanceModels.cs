using avgstef.Core.Results;

namespace avgstef.Core.Maintenance;

/// <summary>
/// A kind of re-creatable data avgstef can clean. Rules only ever cover caches and temporary files that Windows or the
/// owning app rebuilds by itself; documents, downloads and the registry are never cleaned.
/// </summary>
/// <param name="Roots">Folders searched for files. Missing folders are skipped.</param>
/// <param name="Patterns">File name patterns, e.g. "*" or "thumbcache_*.db".</param>
/// <param name="MinimumAge">Files changed more recently than this are left alone, since an app may still be using them.</param>
/// <param name="BlockingProcesses">Process names that must not be running (for example a browser for its cache).</param>
public sealed record CleanupRule(
    string Id,
    string Name,
    string Description,
    string IconKey,
    IReadOnlyList<string> Roots,
    IReadOnlyList<string> Patterns,
    TimeSpan MinimumAge,
    bool Recursive = true,
    bool RequiresAdministrator = false,
    IReadOnlyList<string>? BlockingProcesses = null,
    bool SelectedByDefault = true);

public sealed record CleanupFile(string Path, long Bytes, DateTime LastWriteUtc, string Root);

/// <summary>What a scan found for one rule. <see cref="Files"/> is the exact list a cleanup may delete.</summary>
public sealed record CleanupScanResult(CleanupRule Rule, IReadOnlyList<CleanupFile> Files, string? BlockedReason, bool Truncated)
{
    public long Bytes => Files.Sum(f => f.Bytes);

    public int FileCount => Files.Count;

    public bool IsBlocked => BlockedReason is not null;
}

public sealed record CleanupOutcome(string RuleId, int Deleted, long FreedBytes, int Skipped);

public sealed record CleanupReport(IReadOnlyList<CleanupOutcome> Outcomes)
{
    public long FreedBytes => Outcomes.Sum(o => o.FreedBytes);

    public int Deleted => Outcomes.Sum(o => o.Deleted);

    public int Skipped => Outcomes.Sum(o => o.Skipped);
}

/// <summary>Recycle Bin size and emptying, plus moving single files to it.</summary>
public interface IRecycleBin
{
    /// <summary>Size and item count across all drives, or null when Windows does not report them.</summary>
    (long Bytes, long Items)? Query();

    OperationResult Empty();

    OperationResult MoveToRecycleBin(string path);
}

/// <summary>Deletes what a cleanup found without ever being led to another place by a link.</summary>
public interface ISafeDelete
{
    /// <summary>The real folder behind a path, with every link followed; null when it does not exist.</summary>
    string? ResolveFolder(string path);

    /// <summary>
    /// Deletes one file or empty folder when it really lies inside <paramref name="realRoot"/> and is no link itself.
    /// Returns false when it does not, and throws <see cref="System.IO.IOException"/> when Windows refuses.
    /// </summary>
    bool TryDelete(string path, string realRoot, bool isFolder);
}

public interface IProcessInspector
{
    bool IsRunning(string processName);
}

// ------------------------------------------------------------------ Startup apps

public enum StartupLocation
{
    UserRun,
    MachineRun,
    MachineRun32,
    UserStartupFolder,
    CommonStartupFolder,
}

public sealed record StartupItem(
    string Name,
    string Command,
    StartupLocation Location,
    bool IsEnabled,
    string? FilePath,
    string? Publisher)
{
    public bool RequiresAdministrator => Location is StartupLocation.MachineRun or StartupLocation.MachineRun32 or StartupLocation.CommonStartupFolder;

    public string LocationText => Location switch
    {
        StartupLocation.UserRun => "Registry · your account",
        StartupLocation.MachineRun => "Registry · all users",
        StartupLocation.MachineRun32 => "Registry · all users (32-bit)",
        StartupLocation.UserStartupFolder => "Startup folder · your account",
        _ => "Startup folder · all users",
    };
}

/// <summary>
/// Lists startup apps and turns them on or off the way Task Manager does (the StartupApproved flags), so nothing is
/// deleted and every change can be reversed in avgstef, Task Manager or Settings.
/// </summary>
public interface IStartupManager
{
    IReadOnlyList<StartupItem> List();

    OperationResult SetEnabled(StartupItem item, bool enabled);
}

public static class StartupApproval
{
    /// <summary>Task Manager's flag: the first byte is even (02 or 06) for enabled and odd (03, 07) for disabled.</summary>
    public static bool IsEnabled(byte[]? value) => value is null || value.Length == 0 || (value[0] & 1) == 0;

    public static byte[] Create(bool enabled, DateTimeOffset now)
    {
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled)
        {
            BitConverter.GetBytes(now.ToFileTime()).CopyTo(data, 4);
        }

        return data;
    }
}

public static class StartupCommand
{
    /// <summary>The program path inside a startup command line: the quoted part, or everything up to ".exe".</summary>
    public static string? ExtractPath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end > 1 ? text[1..end] : null;
        }

        var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? text[..(exe + 4)] : text.Split(' ')[0];
    }
}

// ------------------------------------------------------------------ Large files

public sealed record LargeFile(string Path, long Bytes, DateTime LastWriteUtc)
{
    public string Name => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;
}
