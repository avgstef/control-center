using avgstef.Core.Formatting;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using avgstef.Core.Configuration;
using avgstef.Core.Debloat;
using avgstef.Core.Optimization;
using avgstef.Core.Recovery;
using avgstef.Core.Software;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Optimization;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Recovery;

public enum SnapshotActionKind
{
    ApplyTweak,
    UndoTweak,
    RestoreSettings,
    CannotRestore,
}

public sealed record SnapshotAction(SnapshotActionKind Kind, string Description, TweakDefinition? Tweak = null);

/// <summary>
/// Backups and recovery: registry exports of the keys avgstef manages, driver exports, configuration snapshots
/// (with a previewed restore that re-applies or undoes tweaks), and the list of backups on disk.
/// Everything is stored under <c>%APPDATA%\avgstef\backups</c>.
/// </summary>
public sealed class RecoveryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IAppPaths _paths;
    private readonly IProcessRunner _runner;
    private readonly IRegistryAccess _registry;
    private readonly TweakEngine _tweaks;
    private readonly ISettingsService _settings;
    private readonly IAppRemovalStore _removals;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<RecoveryService> _logger;
    private readonly TimeProvider _time;

    private readonly BackupSeal _seal;

    public RecoveryService(
        IAppPaths paths,
        IProcessRunner runner,
        IRegistryAccess registry,
        TweakEngine tweaks,
        ISettingsService settings,
        IAppRemovalStore removals,
        ISystemInfoProvider systemInfo,
        ILogger<RecoveryService> logger,
        TimeProvider time)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _tweaks = tweaks ?? throw new ArgumentNullException(nameof(tweaks));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _removals = removals ?? throw new ArgumentNullException(nameof(removals));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _seal = new BackupSeal(registry);
    }

    public string BackupRoot => _paths.BackupDirectory;

    public static string SystemTool(string exe) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);

    // ------------------------------------------------------------------ Listing

    public IReadOnlyList<BackupEntry> ListBackups()
    {
        var entries = new List<BackupEntry>();
        AddFolders(entries, BackupKind.Registry, "registry", "*.reg");
        AddFolders(entries, BackupKind.Drivers, "drivers", "*.inf");

        var snapshots = Path.Combine(BackupRoot, "snapshots");
        if (Directory.Exists(snapshots))
        {
            foreach (var file in Directory.EnumerateFiles(snapshots, "*.json"))
            {
                var info = new FileInfo(file);
                entries.Add(new BackupEntry(BackupKind.Snapshot, file, info.LastWriteTime, 1, info.Length));
            }
        }

        return entries.OrderByDescending(e => e.Created).ToList();
    }

    public RecoveryResult Delete(BackupEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var full = Path.GetFullPath(entry.Path);
        var root = Path.GetFullPath(BackupRoot) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return new RecoveryResult(false, "Only backups created by avgstef can be deleted here.");
        }

        try
        {
            if (Directory.Exists(full))
            {
                Directory.Delete(full, recursive: true);
                _seal.Forget(full);
            }
            else if (File.Exists(full))
            {
                File.Delete(full);
            }

            return new RecoveryResult(true, $"{entry.Title} deleted.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RecoveryResult(false, $"The backup could not be deleted: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ Registry

    /// <summary>The registry keys avgstef's tweaks touch, as reg.exe paths (only keys that currently exist).</summary>
    public IReadOnlyList<string> ManagedRegistryKeys()
        => TweakCatalog.All
            .SelectMany(t => t.Changes)
            .Where(c => !c.IsPattern)
            .Select(c => (c.Hive, c.KeyPath))
            .Distinct()
            .Where(k => SafeRead(k.Hive, k.KeyPath))
            .Select(k => (k.Hive == RegistryHive.CurrentUser ? "HKCU\\" : "HKLM\\") + k.KeyPath)
            .ToList();

    public async Task<RecoveryResult> BackupRegistryAsync(CancellationToken cancellationToken = default)
    {
        // Only a backup made with administrator rights can be protected, and only a protected one may write machine-wide
        // settings later. Without the rights the backup therefore holds the user's own settings only.
        var isElevated = _systemInfo.IsProcessElevated();
        var all = ManagedRegistryKeys();
        var keys = isElevated ? all : all.Where(k => k.StartsWith("HKCU\\", StringComparison.Ordinal)).ToList();
        if (keys.Count == 0)
        {
            return new RecoveryResult(false, "None of the registry keys avgstef manages exist yet, so there is nothing to back up.");
        }

        var folder = NewFolder("registry");
        var saved = 0;
        var failures = new List<string>();
        for (var i = 0; i < keys.Count; i++)
        {
            var file = Path.Combine(folder, $"{i + 1:00}-{SafeFileName(keys[i])}.reg");
            var result = await _runner.RunAsync(SystemTool("reg.exe"), ["export", keys[i], file, "/y"], null, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0 && File.Exists(file) && new FileInfo(file).Length > 0)
            {
                saved++;
            }
            else
            {
                failures.Add(keys[i]);
            }
        }

        if (saved == 0)
        {
            TryDeleteFolder(folder);
            return new RecoveryResult(false, "Windows did not export any registry keys.");
        }

        if (isElevated)
        {
            _seal.Set(folder);
        }

        _logger.LogInformation("Registry backup with {Count} keys at {Folder}", saved, folder);
        var note = failures.Count == 0 ? string.Empty : $" {Amount.Of(failures.Count, "key")} could not be exported.";
        if (keys.Count < all.Count)
        {
            note += " Machine-wide settings are not in it, because avgstef runs without administrator rights.";
        }

        return new RecoveryResult(true, $"Backed up {Amount.Of(saved, "registry key")}.{note}");
    }

    public async Task<RecoveryResult> RestoreRegistryAsync(BackupEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var files = Directory.Exists(entry.Path) ? Directory.GetFiles(entry.Path, "*.reg").OrderBy(f => f, StringComparer.Ordinal).ToList() : [];
        if (files.Count == 0)
        {
            return new RecoveryResult(false, "This backup contains no registry files.");
        }

        // What a program of the same user could write anyway needs no proof. Everything else does.
        var needsAdmin = files.Any(f => !HoldsOnlyUserSettings(File.ReadAllText(f)));
        if (needsAdmin && !_systemInfo.IsProcessElevated())
        {
            return new RecoveryResult(false, "This backup includes machine-wide settings. Restart avgstef as administrator to restore it.");
        }

        IDisposable? unchanged = null;
        if (needsAdmin && _seal.Check(entry.Path, out unchanged) is { } reason)
        {
            _logger.LogWarning("The registry backup {Folder} was refused", entry.Path);
            return new RecoveryResult(false, reason);
        }

        using var locked = unchanged;
        var imported = 0;
        foreach (var file in files)
        {
            var result = await _runner.RunAsync(SystemTool("reg.exe"), ["import", file], null, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                imported++;
            }
        }

        return imported == files.Count
            ? new RecoveryResult(true, $"Imported {Amount.Of(imported, "registry file")}. Values were written back; values created after the backup were not removed.")
            : new RecoveryResult(false, $"Imported {imported} of {Amount.Of(files.Count, "registry file")}.");
    }

    /// <summary>True when every key in a .reg file belongs to the signed-in user.</summary>
    internal static bool HoldsOnlyUserSettings(string text)
        => text.Split('\n').Select(l => l.TrimStart()).Where(l => l.StartsWith('['))
            .All(l => l.TrimStart('[', '-', ' ') is var key
                && (key.StartsWith("HKEY_CURRENT_USER\\", StringComparison.OrdinalIgnoreCase) || key.StartsWith("HKEY_CURRENT_USER]", StringComparison.OrdinalIgnoreCase)));

    // ------------------------------------------------------------------ Drivers

    public async Task<RecoveryResult> BackupDriversAsync(CancellationToken cancellationToken = default)
    {
        if (!_systemInfo.IsProcessElevated())
        {
            return new RecoveryResult(false, "Backing up drivers needs administrator rights.");
        }

        var folder = NewFolder("drivers");
        var result = await _runner.RunAsync(SystemTool("pnputil.exe"), ["/export-driver", "*", folder], null, cancellationToken).ConfigureAwait(false);
        var count = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.inf", SearchOption.AllDirectories).Count() : 0;
        if (result.ExitCode != 0 || count == 0)
        {
            TryDeleteFolder(folder);
            return new RecoveryResult(false, $"Windows did not export the drivers (pnputil exit code {result.ExitCode}).");
        }

        _seal.Set(folder);
        _logger.LogInformation("Driver backup with {Count} drivers at {Folder}", count, folder);
        return new RecoveryResult(true, $"Backed up {Amount.Of(count, "third-party driver package")}.");
    }

    public async Task<RecoveryResult> RestoreDriversAsync(BackupEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!_systemInfo.IsProcessElevated())
        {
            return new RecoveryResult(false, "Restoring drivers needs administrator rights.");
        }

        if (_seal.Check(entry.Path, out var unchanged) is { } reason)
        {
            _logger.LogWarning("The driver backup {Folder} was refused", entry.Path);
            return new RecoveryResult(false, reason);
        }

        using var locked = unchanged;
        var result = await _runner.RunAsync(SystemTool("pnputil.exe"), ["/add-driver", Path.Combine(entry.Path, "*.inf"), "/subdirs", "/install"], null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => new RecoveryResult(true, "Drivers added back to Windows' driver store; Windows uses them for matching devices."),
            3010 => new RecoveryResult(true, "Drivers added back. A restart is needed to finish (avgstef never restarts for you)."),
            _ => new RecoveryResult(false, $"pnputil reported exit code {result.ExitCode}. Some drivers may not have been added; newer drivers already installed are kept by Windows."),
        };
    }

    // ------------------------------------------------------------------ Configuration snapshots

    public async Task<RecoveryResult> CreateSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var statuses = await _tweaks.GetStatusAsync(TweakCatalog.All, cancellationToken).ConfigureAwait(false);
        var removed = await _removals.GetRemovedAsync(cancellationToken).ConfigureAwait(false);
        var os = _systemInfo.GetOperatingSystem();
        var snapshot = new ConfigurationSnapshot(
            ConfigurationSnapshot.CurrentVersion,
            _time.GetLocalNow(),
            _systemInfo.MachineName,
            os.BuildLabel,
            _settings.Current,
            statuses.Where(s => s.State == TweakState.Applied).Select(s => s.Tweak.Id).ToList(),
            removed.Select(r => r.DisplayName).ToList());

        var folder = Path.Combine(BackupRoot, "snapshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"snapshot-{Stamp()}.json");
        for (var n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(folder, $"snapshot-{Stamp()}-{n}.json");
        }

        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(snapshot, JsonOptions), cancellationToken).ConfigureAwait(false);
        return new RecoveryResult(true, $"Snapshot saved: {Amount.Of(snapshot.AppliedTweakIds.Count, "applied tweak")}, settings and {Amount.Of(snapshot.RemovedApps.Count, "removed app")}.");
    }

    public async Task<ConfigurationSnapshot> LoadSnapshotAsync(string path, CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var snapshot = JsonSerializer.Deserialize<ConfigurationSnapshot>(json, JsonOptions)
                       ?? throw new InvalidDataException("The snapshot file is empty.");
        if (snapshot.Version > ConfigurationSnapshot.CurrentVersion)
        {
            throw new InvalidDataException("This snapshot was created by a newer avgstef.");
        }

        AppSettingsValidator.Normalize(snapshot.Settings);
        return snapshot;
    }

    /// <summary>What restoring a snapshot would do, for review before anything changes.</summary>
    public async Task<IReadOnlyList<SnapshotAction>> PlanRestoreAsync(ConfigurationSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var wanted = snapshot.AppliedTweakIds.ToHashSet(StringComparer.Ordinal);
        var actions = new List<SnapshotAction>();
        foreach (var status in await _tweaks.GetStatusAsync(TweakCatalog.All, cancellationToken).ConfigureAwait(false))
        {
            var applied = status.State == TweakState.Applied;
            var want = wanted.Contains(status.Tweak.Id);
            if (want && !applied && status.Tweak.IsRetired)
            {
                actions.Add(new SnapshotAction(SnapshotActionKind.CannotRestore, $"“{status.Tweak.Name}” stays off, because avgstef no longer offers it. {status.Tweak.RetiredBecause}"));
            }
            else if (want && !applied && status.State != TweakState.Unsupported)
            {
                actions.Add(new SnapshotAction(
                    SnapshotActionKind.ApplyTweak,
                    status.Tweak.HasCaution ? $"Apply “{status.Tweak.Name}” (expert: {status.Tweak.Caution})" : $"Apply “{status.Tweak.Name}”",
                    status.Tweak));
            }
            else if (!want && applied && status.HasBackup)
            {
                actions.Add(new SnapshotAction(SnapshotActionKind.UndoTweak, $"Undo “{status.Tweak.Name}”", status.Tweak));
            }
            else if (!want && applied)
            {
                actions.Add(new SnapshotAction(SnapshotActionKind.CannotRestore, $"“{status.Tweak.Name}” was set outside avgstef and has no saved original; it stays as it is"));
            }
        }

        if (!snapshot.Settings.HasSameValues(_settings.Current))
        {
            actions.Add(new SnapshotAction(SnapshotActionKind.RestoreSettings, "Restore avgstef's own settings"));
        }

        return actions;
    }

    public async Task<RecoveryResult> ExecuteRestoreAsync(ConfigurationSnapshot snapshot, IReadOnlyList<SnapshotAction> plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(plan);
        var done = 0;
        var failures = new List<string>();
        foreach (var action in plan)
        {
            switch (action.Kind)
            {
                case SnapshotActionKind.ApplyTweak:
                    Track(await _tweaks.ApplyAsync(action.Tweak!, cancellationToken).ConfigureAwait(false));
                    break;
                case SnapshotActionKind.UndoTweak:
                    Track(await _tweaks.RevertAsync(action.Tweak!, cancellationToken).ConfigureAwait(false));
                    break;
                case SnapshotActionKind.RestoreSettings:
                    await _settings.SaveAsync(snapshot.Settings, cancellationToken).ConfigureAwait(false);
                    done++;
                    break;
            }
        }

        void Track(TweakResult result)
        {
            if (result.Succeeded)
            {
                done++;
            }
            else
            {
                failures.Add(result.Message);
            }
        }

        return failures.Count == 0
            ? new RecoveryResult(true, $"Configuration restored: {Amount.Of(done, "change")} applied and verified.")
            : new RecoveryResult(false, $"{Amount.Of(done, "change")} restored, {failures.Count} failed: {string.Join(" ", failures)}");
    }

    // ------------------------------------------------------------------ Helpers

    private void AddFolders(List<BackupEntry> entries, BackupKind kind, string name, string pattern)
    {
        var root = Path.Combine(BackupRoot, name);
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
            var count = files.Count(f => f.Name.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase));
            entries.Add(new BackupEntry(kind, folder, Directory.GetCreationTime(folder), count, files.Sum(f => f.Length)));
        }
    }

    private string NewFolder(string kind)
    {
        // Never reuse an existing folder: a failed backup deletes its folder, which must not be an earlier backup.
        var baseFolder = Path.Combine(BackupRoot, kind, Stamp());
        var folder = baseFolder;
        for (var n = 2; Directory.Exists(folder); n++)
        {
            folder = $"{baseFolder}-{n}";
        }

        Directory.CreateDirectory(folder);
        return folder;
    }

    private string Stamp() => _time.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    private bool SafeRead(RegistryHive hive, string keyPath)
    {
        try
        {
            return _registry.Read(hive, keyPath, string.Empty).KeyExists;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private static string SafeFileName(string text)
        => string.Concat(text.Split('\\').Last().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
