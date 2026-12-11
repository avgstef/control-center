using avgstef.Core.Maintenance;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Maintenance;

/// <summary>
/// Finds and removes re-creatable temporary files. A scan always comes first and shows exactly what would be removed;
/// a cleanup only deletes files from that scan that still exist, are still old enough and still sit inside the rule's
/// folder. Locked files are skipped, links and junctions are never followed, and freed space is counted per file that
/// is really gone afterwards.
/// </summary>
public sealed class CleanupService
{
    public const int MaxFilesPerRule = 200_000;

    private readonly IProcessInspector _processes;
    private readonly TimeProvider _time;
    private readonly ILogger<CleanupService> _logger;

    public CleanupService(IReadOnlyList<CleanupRule> rules, IProcessInspector processes, TimeProvider time, ILogger<CleanupService> logger)
    {
        Rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<CleanupRule> Rules { get; }

    public Task<IReadOnlyList<CleanupScanResult>> ScanAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        => Task.Run<IReadOnlyList<CleanupScanResult>>(() =>
        {
            var results = new List<CleanupScanResult>();
            foreach (var rule in Rules)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"Scanning {rule.Name}…");
                results.Add(ScanRule(rule, cancellationToken));
            }

            return results;
        }, cancellationToken);

    internal CleanupScanResult ScanRule(CleanupRule rule, CancellationToken cancellationToken)
    {
        var blocker = rule.BlockingProcesses?.FirstOrDefault(_processes.IsRunning);
        if (blocker is not null)
        {
            return new CleanupScanResult(rule, [], $"Close {FriendlyProcess(blocker)} first; its cache is in use while it runs.", false);
        }

        var cutoff = _time.GetUtcNow().UtcDateTime - rule.MinimumAge;
        var files = new List<CleanupFile>();
        var truncated = false;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = rule.Recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            ReturnSpecialDirectories = false,
        };

        foreach (var root in rule.Roots.Select(Normalize).Where(r => r is not null && Directory.Exists(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var pattern in rule.Patterns)
            {
                try
                {
                    foreach (var path in Directory.EnumerateFiles(root!, pattern, options))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (files.Count >= MaxFilesPerRule)
                        {
                            truncated = true;
                            break;
                        }

                        try
                        {
                            var info = new FileInfo(path);
                            if (info.LastWriteTimeUtc <= cutoff && IsInside(info.FullName, root!))
                            {
                                files.Add(new CleanupFile(info.FullName, info.Length, info.LastWriteTimeUtc, root!));
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // File vanished or cannot be read; it is simply not offered.
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    _logger.LogDebug(ex, "Could not scan {Root}", root);
                }
            }
        }

        return new CleanupScanResult(rule, files.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList(), null, truncated);
    }

    public Task<CleanupReport> CleanAsync(IEnumerable<CleanupScanResult> selected, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var work = selected.Where(s => !s.IsBlocked && s.FileCount > 0).ToList();
        return Task.Run(() =>
        {
            var outcomes = new List<CleanupOutcome>();
            foreach (var scan in work)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report($"Cleaning {scan.Rule.Name}…");
                outcomes.Add(CleanRule(scan, cancellationToken));
            }

            var report = new CleanupReport(outcomes);
            _logger.LogInformation("Cleanup removed {Deleted} file(s), freed {Bytes} bytes, skipped {Skipped}", report.Deleted, report.FreedBytes, report.Skipped);
            return report;
        }, cancellationToken);
    }

    private CleanupOutcome CleanRule(CleanupScanResult scan, CancellationToken cancellationToken)
    {
        // Re-check blockers: the browser may have been opened since the scan.
        if (scan.Rule.BlockingProcesses?.Any(_processes.IsRunning) == true)
        {
            return new CleanupOutcome(scan.Rule.Id, 0, 0, scan.FileCount);
        }

        var cutoff = _time.GetUtcNow().UtcDateTime - scan.Rule.MinimumAge;
        int deleted = 0, skipped = 0;
        long freed = 0;
        foreach (var file in scan.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(file.Path);
                if (!info.Exists)
                {
                    continue;
                }

                if (!IsInside(info.FullName, file.Root)
                    || info.LastWriteTimeUtc > cutoff
                    || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                {
                    skipped++;
                    continue;
                }

                if ((info.Attributes & FileAttributes.ReadOnly) != 0)
                {
                    info.Attributes &= ~FileAttributes.ReadOnly;
                }

                var size = info.Length;
                info.Delete();
                if (!File.Exists(file.Path))
                {
                    deleted++;
                    freed += size;
                }
                else
                {
                    skipped++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In use or protected: leave it.
                skipped++;
            }
        }

        RemoveEmptyFolders(scan);
        return new CleanupOutcome(scan.Rule.Id, deleted, freed, skipped);
    }

    /// <summary>Removes folders that became empty below each root (never the root itself).</summary>
    private void RemoveEmptyFolders(CleanupScanResult scan)
    {
        if (!scan.Rule.Recursive)
        {
            return;
        }

        foreach (var root in scan.Files.Select(f => f.Root).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var directory in Directory.EnumerateDirectories(root, "*", options).OrderByDescending(d => d.Length))
                {
                    try
                    {
                        if (IsInside(directory, root) && !Directory.EnumerateFileSystemEntries(directory).Any())
                        {
                            Directory.Delete(directory);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // In use; fine.
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Could not tidy folders in {Root}", root);
            }
        }
    }

    internal static bool IsInside(string path, string root)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Normalize(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        try
        {
            var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(root));

            // Never treat a drive root or a user's top-level folder as a cleanup root.
            return Path.GetPathRoot(full) is { } drive && string.Equals(Path.TrimEndingDirectorySeparator(full), Path.TrimEndingDirectorySeparator(drive), StringComparison.OrdinalIgnoreCase)
                ? null
                : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string FriendlyProcess(string name) => name.ToLowerInvariant() switch
    {
        "msedge" => "Microsoft Edge",
        "chrome" => "Google Chrome",
        "firefox" => "Firefox",
        "brave" => "Brave",
        _ => name,
    };
}

/// <summary>The built-in cleanup rules for Windows.</summary>
public static class CleanupRules
{
    public static IReadOnlyList<CleanupRule> ForWindows()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var oneDay = TimeSpan.FromDays(1);

        return
        [
            new("user-temp", "Your temporary files", "Files apps left in your Temp folder. Only files older than a day.",
                "Icon.Folder", [Path.GetTempPath()], ["*"], oneDay),
            new("windows-temp", "Windows temporary files", "The Windows Temp folder. Older than a day; needs administrator rights.",
                "Icon.Monitor", [Path.Combine(windows, "Temp")], ["*"], oneDay, RequiresAdministrator: true),
            new("thumbnails", "Thumbnail cache", "Picture previews File Explorer rebuilds when needed. Files Explorer is using are skipped.",
                "Icon.Grid", [Path.Combine(local, "Microsoft", "Windows", "Explorer")], ["thumbcache_*.db"], TimeSpan.Zero, Recursive: false),
            new("shader-cache", "DirectX shader cache", "Compiled graphics shaders that games rebuild automatically.",
                "Icon.Gpu", [Path.Combine(local, "D3DSCache")], ["*"], oneDay),
            new("crash-dumps", "App crash dumps", "Memory dumps written when apps crashed.",
                "Icon.Warning", [Path.Combine(local, "CrashDumps")], ["*.dmp"], TimeSpan.Zero),
            new("error-reports", "Windows error reports", "Archived and queued problem reports for your account.",
                "Icon.Pulse", [Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive"), Path.Combine(local, "Microsoft", "Windows", "WER", "ReportQueue")], ["*"], TimeSpan.Zero),
            new("edge-cache", "Microsoft Edge cache", "Downloaded web page data. Sign-ins, history and passwords are kept.",
                "Icon.Network", ProfileFolders(Path.Combine(local, "Microsoft", "Edge", "User Data"), "Cache", "Code Cache"), ["*"], TimeSpan.Zero,
                BlockingProcesses: ["msedge"], SelectedByDefault: false),
            new("chrome-cache", "Google Chrome cache", "Downloaded web page data. Sign-ins, history and passwords are kept.",
                "Icon.Network", ProfileFolders(Path.Combine(local, "Google", "Chrome", "User Data"), "Cache", "Code Cache"), ["*"], TimeSpan.Zero,
                BlockingProcesses: ["chrome"], SelectedByDefault: false),
            new("firefox-cache", "Firefox cache", "Downloaded web page data. Sign-ins, history and passwords are kept.",
                "Icon.Network", SubFolders(Path.Combine(local, "Mozilla", "Firefox", "Profiles"), "cache2"), ["*"], TimeSpan.Zero,
                BlockingProcesses: ["firefox"], SelectedByDefault: false),
        ];
    }

    /// <summary>Chromium keeps one folder per profile ("Default", "Profile 1", …) under User Data.</summary>
    internal static IReadOnlyList<string> ProfileFolders(string userData, params string[] cacheFolders)
    {
        if (!Directory.Exists(userData))
        {
            return [];
        }

        try
        {
            return Directory.EnumerateDirectories(userData)
                .Where(d => Path.GetFileName(d) is { } name && (name == "Default" || name.StartsWith("Profile ", StringComparison.Ordinal)))
                .SelectMany(profile => cacheFolders.Select(cache => Path.Combine(profile, cache)))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static IReadOnlyList<string> SubFolders(string parent, string child)
    {
        if (!Directory.Exists(parent))
        {
            return [];
        }

        try
        {
            return Directory.EnumerateDirectories(parent).Select(d => Path.Combine(d, child)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
