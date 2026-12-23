using avgstef.Core.Maintenance;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Maintenance;

/// <summary>
/// Finds and removes re-creatable temporary files. A scan always comes first and shows exactly what would be removed;
/// a cleanup only deletes files from that scan that still exist, are still old enough and still sit inside the rule's
/// folder. Locked files are skipped, links and junctions are never followed (a root that leads to a protected folder is left alone), and freed space is counted per file that
/// is really gone afterwards.
/// </summary>
public sealed class CleanupService
{
    public const int MaxFilesPerRule = 200_000;

    private readonly IProcessInspector _processes;
    private readonly ISafeDelete _delete;
    private readonly TimeProvider _time;
    private readonly ILogger<CleanupService> _logger;

    public CleanupService(IReadOnlyList<CleanupRule> rules, IProcessInspector processes, ISafeDelete delete, TimeProvider time, ILogger<CleanupService> logger)
    {
        Rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _delete = delete ?? throw new ArgumentNullException(nameof(delete));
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
            if (RealRoot(root!) is null)
            {
                _logger.LogWarning("{Root} leads to a protected folder, so it is not cleaned", root);
                continue;
            }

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
        var roots = scan.Files.Select(f => f.Root).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(r => r, RealRoot, StringComparer.OrdinalIgnoreCase);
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

                if (roots[file.Root] is not { } realRoot
                    || !IsInside(info.FullName, file.Root)
                    || info.LastWriteTimeUtc > cutoff
                    || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0)
                {
                    skipped++;
                    continue;
                }

                var size = info.Length;
                if (_delete.TryDelete(file.Path, realRoot, isFolder: false) && !File.Exists(file.Path))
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
            if (RealRoot(root) is not { } realRoot)
            {
                continue;
            }

            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var directory in Directory.EnumerateDirectories(root, "*", options).OrderByDescending(d => d.Length))
                {
                    try
                    {
                        if (IsInside(directory, root) && !Directory.EnumerateFileSystemEntries(directory).Any())
                        {
                            _delete.TryDelete(directory, realRoot, isFolder: true);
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

    /// <summary>
    /// The real folder behind a root, or null when a link in it leads somewhere avgstef must not clean. With administrator
    /// rights a changed Temp folder could otherwise point a cleanup at Windows itself.
    /// </summary>
    private string? RealRoot(string root)
        => _delete.ResolveFolder(root) is { } real && !LeadsElsewhere(root, real, ProtectedFolders()) ? real : null;

    /// <summary>True when <paramref name="real"/> is in, or holds, a protected folder that <paramref name="root"/> does not name itself.</summary>
    internal static bool LeadsElsewhere(string root, string real, IEnumerable<string> protectedFolders)
        => string.Equals(Path.TrimEndingDirectorySeparator(real), Path.TrimEndingDirectorySeparator(Path.GetPathRoot(real) ?? string.Empty), StringComparison.OrdinalIgnoreCase)
            || protectedFolders.Any(p => (IsSameOrInside(real, p) && !IsSameOrInside(root, p)) || IsSameOrInside(p, real));

    internal static bool IsSameOrInside(string path, string folder)
        => IsInside(path, folder) || string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase);

    /// <summary>Folders with programs, Windows or personal files.</summary>
    internal static IReadOnlyList<string> ProtectedFolders()
        => new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic,
        }.Select(f => Environment.GetFolderPath(f)).Where(f => f.Length > 0).ToList();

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
                "Icon.Folder", [UserTemp(local, windows)], ["*"], oneDay),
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

    /// <summary>The Temp folder is only a setting, so one inside Windows or a programs folder is not believed.</summary>
    private static string UserTemp(string local, string windows)
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        var isWindowsTemp = CleanupService.IsSameOrInside(temp, Path.Combine(windows, "Temp")) || CleanupService.IsSameOrInside(temp, Path.Combine(windows, "SystemTemp"));
        return !isWindowsTemp && CleanupService.ProtectedFolders().Any(p => CleanupService.IsSameOrInside(temp, p) || CleanupService.IsSameOrInside(p, temp))
            ? Path.Combine(local, "Temp")
            : temp;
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
