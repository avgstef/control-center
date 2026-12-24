using System.Security;
using avgstef.Core.Optimization;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Optimization;

/// <summary>
/// Applies and undoes tweaks: reads the current state, saves the original values before writing, writes, reads back to
/// verify, and restores the originals (including deleting keys it created, once they are empty) on undo. A failure part-way through puts back
/// whatever was already changed. Registry paths with <c>*</c> are expanded to the matching keys on this PC (for example
/// the real graphics card's driver key), and <see cref="SystemAction"/>s run through <see cref="ISystemActionRunner"/>.
/// </summary>
public sealed class TweakEngine
{
    /// <summary>Upper bound on keys a single pattern may expand to, so a broad pattern can never touch the whole registry.</summary>
    internal const int MaxPatternMatches = 256;

    private readonly IRegistryAccess _registry;
    private readonly ITweakBackupStore _backups;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<TweakEngine> _logger;
    private readonly TimeProvider _time;
    private readonly ISystemActionRunner? _actions;

    public TweakEngine(
        IRegistryAccess registry,
        ITweakBackupStore backups,
        ISystemInfoProvider systemInfo,
        ILogger<TweakEngine> logger,
        TimeProvider time,
        ISystemActionRunner? actions = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _actions = actions;
    }

    public async Task<IReadOnlyList<TweakStatus>> GetStatusAsync(IReadOnlyList<TweakDefinition> tweaks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tweaks);
        var withBackup = await _backups.GetTweakIdsWithBackupAsync(cancellationToken).ConfigureAwait(false);
        var build = _systemInfo.GetOperatingSystem().BuildNumber;
        var results = new List<TweakStatus>(tweaks.Count);
        foreach (var tweak in tweaks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await ReadStatusAsync(tweak, build, withBackup.Contains(tweak.Id), cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    public async Task<TweakResult> ApplyAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tweak);
        if (tweak.RetiredBecause is { } reason)
        {
            return new TweakResult(false, $"avgstef no longer offers this. {reason}");
        }

        if (!tweak.Supports(_systemInfo.GetOperatingSystem().BuildNumber))
        {
            return new TweakResult(false, "This tweak is not supported on this version of Windows.");
        }

        if (tweak.RequiresAdministrator && !_systemInfo.IsProcessElevated())
        {
            return new TweakResult(false, "This tweak changes machine-wide settings and needs avgstef to run as administrator.");
        }

        if (tweak.SystemActions.Count > 0 && _actions is null)
        {
            return new TweakResult(false, "This tweak uses Windows tools that are not available in this build of avgstef.");
        }

        List<RegistryChange> changes;
        List<(SystemAction Action, SystemActionState State)> actions;
        try
        {
            changes = ActiveChanges(tweak);
            actions = await ReadActionsAsync(tweak, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            return new TweakResult(false, $"Nothing was changed: the current settings could not be read ({ex.Message}).");
        }

        var unreadable = actions.FirstOrDefault(a => a.State.Error is not null);
        if (unreadable.Action is not null)
        {
            return new TweakResult(false, $"Nothing was changed: {unreadable.State.Error}");
        }

        actions = actions.Where(a => a.State.Available).ToList();
        if (changes.Count == 0 && actions.Count == 0)
        {
            return new TweakResult(false, "The Windows component this tweak changes is not installed on this PC, so there is nothing to change.");
        }

        List<TweakBackupEntry> snapshot;
        bool isFirstTime;
        try
        {
            snapshot = changes.Select(c => Capture(tweak.Id, c)).ToList();
            snapshot.AddRange(actions.Select(a => CaptureAction(tweak.Id, a.Action, a.State)));

            // Keep the very first backup: if a tweak is re-applied, the original values must not be overwritten. Places that
            // were not there the first time, such as the key of a new graphics card, still need their own original.
            var existing = await _backups.GetAsync(tweak.Id, cancellationToken).ConfigureAwait(false);
            isFirstTime = existing.Count == 0;
            var missing = isFirstTime ? snapshot : WithoutOriginal(snapshot, existing, changes, actions);
            if (missing.Count > 0)
            {
                await _backups.SaveAsync(missing, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsRegistryOrStoreError(ex))
        {
            _logger.LogError(ex, "Could not back up {TweakId}", tweak.Id);
            return new TweakResult(false, $"Nothing was changed: the original values could not be saved ({ex.Message}).");
        }

        // From here on a cancel would leave half of the tweak behind, so it is finished or put back completely.
        cancellationToken.ThrowIfCancellationRequested();
        cancellationToken = CancellationToken.None;
        var registrySnapshot = snapshot.Where(e => !e.IsSystemAction).ToList();
        var written = new List<int>();
        try
        {
            for (var i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                _registry.Write(change.Hive, change.KeyPath, change.ValueName, change.Type, change.Value);
                written.Add(i);
            }
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            _logger.LogError(ex, "Applying {TweakId} failed; restoring", tweak.Id);
            // The change that was refused counts as well: its key may have been made before Windows refused the value.
            RestoreEntries(registrySnapshot.Take(written.Count + 1));
            await DeleteBackupIfPutBackAsync(tweak, isFirstTime, registrySnapshot, actions).ConfigureAwait(false);
            return new TweakResult(false, $"Windows refused the change ({ex.Message}). Values already written were restored.");
        }

        var done = new List<(SystemAction Action, SystemActionState State)>();
        foreach (var item in actions)
        {
            var error = await _actions!.ApplyAsync(item.Action, cancellationToken).ConfigureAwait(false);
            if (error is not null)
            {
                _logger.LogError("Applying {TweakId} failed at {Action}: {Error}", tweak.Id, item.Action.DisplayText, error);
                await RestoreActionsAsync(done, cancellationToken).ConfigureAwait(false);
                RestoreEntries(registrySnapshot);
                await DeleteBackupIfPutBackAsync(tweak, isFirstTime, registrySnapshot, actions).ConfigureAwait(false);
                return new TweakResult(false, $"Windows refused “{item.Action.DisplayText}” ({error}). Everything already changed was put back.");
            }

            done.Add(item);
        }

        var verified = changes.All(c => RegistryValueFormat.AreEqual(_registry.Read(c.Hive, c.KeyPath, c.ValueName).Value, c.Value));
        foreach (var item in actions)
        {
            var now = await _actions!.ReadAsync(item.Action, cancellationToken).ConfigureAwait(false);
            verified &= ISystemActionRunner.Matches(item.Action, now.Current);
        }

        if (!verified)
        {
            await RestoreActionsAsync(done, cancellationToken).ConfigureAwait(false);
            RestoreEntries(registrySnapshot);
            await DeleteBackupIfPutBackAsync(tweak, isFirstTime, registrySnapshot, actions).ConfigureAwait(false);
            return new TweakResult(false, "The change did not stick (a policy or another program may control it). The original values were restored.");
        }

        _logger.LogInformation("Applied tweak {TweakId}", tweak.Id);
        return new TweakResult(true, $"{tweak.Name}: applied and verified. {tweak.EffectText}.");
    }

    public async Task<TweakResult> RevertAsync(TweakDefinition tweak, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tweak);
        if (tweak.RequiresAdministrator && !_systemInfo.IsProcessElevated())
        {
            return new TweakResult(false, "Undoing this tweak needs avgstef to run as administrator.");
        }

        IReadOnlyList<TweakBackupEntry> backup;
        try
        {
            backup = await _backups.GetAsync(tweak.Id, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsRegistryOrStoreError(ex))
        {
            return new TweakResult(false, $"The saved original values could not be read ({ex.Message}).");
        }

        if (backup.Count == 0)
        {
            return new TweakResult(false, "There is no saved original for this tweak (it was changed outside avgstef), so it cannot be undone automatically.");
        }

        var saved = backup.Where(e => !e.IsSystemAction).ToList();
        var registryEntries = saved.Where(tweak.Owns).Select(Repair).ToList();
        var foreign = saved.Count - registryEntries.Count;
        if (foreign > 0)
        {
            _logger.LogWarning("{Count} saved value(s) of {TweakId} are for places this tweak never changes; they are ignored", foreign, tweak.Id);
            if (registryEntries.Count == 0)
            {
                return new TweakResult(false, "Nothing was changed: the saved originals do not belong to this tweak, so the backup file was changed by something else.");
            }
        }

        var actionEntries = backup.Where(e => e.IsSystemAction).ToList();
        try
        {
            RestoreEntries(registryEntries, throwOnError: true);
        }
        catch (Exception ex) when (IsRegistryError(ex) || ex is FormatException)
        {
            _logger.LogError(ex, "Undo of {TweakId} failed", tweak.Id);
            return new TweakResult(false, $"Windows refused to restore the original values ({ex.Message}). The backup is kept so you can try again.");
        }

        var verified = registryEntries.All(IsRestored);
        foreach (var entry in Enumerable.Reverse(actionEntries))
        {
            var action = tweak.SystemActions.FirstOrDefault(a => a.BackupKey == entry.KeyPath);
            if (action is null || _actions is null)
            {
                _logger.LogWarning("No action definition for backup {Key} of {TweakId}", entry.KeyPath, tweak.Id);
                verified = false;
                continue;
            }

            var previous = entry.ValueExisted ? entry.Value : null;
            var error = await _actions.RestoreAsync(action, previous, cancellationToken).ConfigureAwait(false);
            if (error is not null)
            {
                _logger.LogError("Undo of {TweakId} failed at {Action}: {Error}", tweak.Id, action.DisplayText, error);
                return new TweakResult(false, $"Windows refused to restore “{action.DisplayText}” ({error}). The backup is kept so you can try again.");
            }

            var now = await _actions.ReadAsync(action, cancellationToken).ConfigureAwait(false);
            verified &= SameValue(now.Current, previous);
        }

        if (!verified)
        {
            return new TweakResult(false, "The original values could not be confirmed after undo. The backup is kept so you can try again.");
        }

        await _backups.DeleteAsync(tweak.Id, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Reverted tweak {TweakId}", tweak.Id);
        var note = saved.Any(e => IsIncomplete(e)) ? " One value goes back to Windows' own default, because an older avgstef could not save it." : string.Empty;
        return new TweakResult(true, $"{tweak.Name}: original settings restored and verified. {tweak.EffectText}.{note}");
    }

    /// <summary>
    /// avgstef 2.1 and older saved only numbers and texts with their type. A 64-bit number can still be recognised; anything
    /// else was not kept, and removing the value gives Windows' own default.
    /// </summary>
    private static TweakBackupEntry Repair(TweakBackupEntry entry)
        => IsIncomplete(entry) ? entry with { ValueExisted = false, Value = null }
            : entry is { ValueExisted: true, Type: null } ? entry with { Type = RegistryValueType.QWord }
            : entry;

    private static bool IsIncomplete(TweakBackupEntry entry)
        => entry is { IsSystemAction: false, ValueExisted: true, Type: null }
            && !long.TryParse(entry.Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _);

    internal async Task<TweakStatus> ReadStatusAsync(TweakDefinition tweak, int build, bool hasBackup, CancellationToken cancellationToken = default)
    {
        if (!tweak.Supports(build) && !hasBackup)
        {
            return new TweakStatus(tweak, TweakState.Unsupported, [], hasBackup);
        }

        var (current, matches, relevant) = ReadRegistry(tweak);
        if (tweak.SystemActions.Count > 0)
        {
            if (_actions is null)
            {
                current.AddRange(tweak.SystemActions.Select(_ => "unavailable"));
            }
            else
            {
                foreach (var action in tweak.SystemActions)
                {
                    SystemActionState state;
                    try
                    {
                        state = await _actions.ReadAsync(action, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Could not read {Action}", action.DisplayText);
                        state = new SystemActionState(true, null, ex.Message);
                    }

                    if (!state.Available)
                    {
                        current.Add("not on this PC");
                        continue;
                    }

                    relevant++;
                    current.Add(state.Error is not null ? "unreadable" : state.Current ?? "not set");
                    if (state.Error is null && ISystemActionRunner.Matches(action, state.Current))
                    {
                        matches++;
                    }
                }
            }
        }

        var stateResult = relevant == 0 ? TweakState.Unsupported
            : matches == 0 ? TweakState.NotApplied
            : matches == relevant ? TweakState.Applied
            : TweakState.Partial;
        return new TweakStatus(tweak, stateResult, current, hasBackup);
    }

    /// <summary>Registry part of a tweak's status. Synchronous: the registry is local and fast.</summary>
    internal TweakStatus ReadStatus(TweakDefinition tweak, int build, bool hasBackup)
    {
        if (!tweak.Supports(build) && !hasBackup)
        {
            return new TweakStatus(tweak, TweakState.Unsupported, [], hasBackup);
        }

        var (current, matches, relevant) = ReadRegistry(tweak);
        var state = relevant == 0 ? TweakState.Unsupported
            : matches == 0 ? TweakState.NotApplied
            : matches == relevant ? TweakState.Applied
            : TweakState.Partial;
        return new TweakStatus(tweak, state, current, hasBackup);
    }

    private (List<string> Current, int Matches, int Relevant) ReadRegistry(TweakDefinition tweak)
    {
        var current = new List<string>();
        var matches = 0;
        var relevant = 0;
        foreach (var pattern in tweak.Changes)
        {
            List<RegistryChange> concrete;
            try
            {
                concrete = Expand(pattern);
            }
            catch (Exception ex) when (IsRegistryError(ex))
            {
                current.Add("unreadable");
                relevant++;
                continue;
            }

            if (concrete.Count == 0)
            {
                current.Add("no matching device");
                continue;
            }

            // One status line per catalog entry, so the UI can show it beside the change; patterns are summarised.
            var lines = new List<string>();
            var matchedHere = 0;
            foreach (var change in concrete)
            {
                try
                {
                    if (!IsPresent(change))
                    {
                        continue;
                    }

                    var read = _registry.Read(change.Hive, change.KeyPath, change.ValueName);
                    relevant++;
                    lines.Add(read.ValueExists ? RegistryValueFormat.Format(read.Value) : "not set");
                    if (read.ValueExists && RegistryValueFormat.AreEqual(read.Value, change.Value))
                    {
                        matches++;
                        matchedHere++;
                    }
                }
                catch (Exception ex) when (IsRegistryError(ex))
                {
                    relevant++;
                    lines.Add("unreadable");
                }
            }

            current.Add(Summarise(lines, matchedHere));
        }

        return (current, matches, relevant);
    }

    /// <summary>
    /// The concrete registry changes on this PC: patterns are expanded, and values whose key (or guard key) must
    /// already exist are skipped when it does not.
    /// </summary>
    internal List<RegistryChange> ActiveChanges(TweakDefinition tweak)
        => tweak.Changes.SelectMany(Expand).Where(IsPresent).ToList();

    /// <summary>Expands the <c>*</c> segments of a change's key path into the keys that exist on this PC.</summary>
    internal List<RegistryChange> Expand(RegistryChange change)
    {
        if (!change.IsPattern)
        {
            return [change];
        }

        var parts = change.KeyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var lastWildcard = Array.LastIndexOf(parts, "*");
        var prefixes = new List<string> { string.Empty };
        for (var i = 0; i <= lastWildcard; i++)
        {
            if (parts[i] == "*")
            {
                var next = new List<string>();
                foreach (var prefix in prefixes)
                {
                    foreach (var name in SafeSubKeys(change.Hive, prefix))
                    {
                        next.Add(Join(prefix, name));
                        if (next.Count >= MaxPatternMatches)
                        {
                            break;
                        }
                    }
                }

                prefixes = next;
            }
            else
            {
                prefixes = prefixes.Select(p => Join(p, parts[i])).ToList();
            }
        }

        var suffix = string.Join('\\', parts.Skip(lastWildcard + 1));
        return prefixes
            .Where(p => MatchesFilter(change.Hive, p, change.Filter))
            .Take(MaxPatternMatches)
            .Select(p => change with { KeyPath = suffix.Length == 0 ? p : Join(p, suffix), Filter = null })
            .ToList();
    }

    private IReadOnlyList<string> SafeSubKeys(RegistryHive hive, string path)
    {
        try
        {
            return _registry.GetSubKeyNames(hive, path);
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            return [];
        }
    }

    private bool MatchesFilter(RegistryHive hive, string keyPath, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        var separator = filter.IndexOf('=', StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        var valueName = filter[..separator];
        var texts = filter[(separator + 1)..].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try
        {
            var read = _registry.Read(hive, keyPath, valueName);
            var value = read.ValueExists ? RegistryValueFormat.Format(read.Value) : null;
            return value is not null && texts.Any(t => value.Contains(t, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            return false;
        }
    }

    private bool IsPresent(RegistryChange change)
    {
        if (change.GuardKey is { } guard && !KeyExists(change.Hive, guard))
        {
            return false;
        }

        return !change.RequiresKey || KeyExists(change.Hive, change.KeyPath);
    }

    private bool KeyExists(RegistryHive hive, string keyPath)
    {
        try
        {
            return _registry.Read(hive, keyPath, string.Empty).KeyExists;
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            // Unreadable keys are treated as present, so the write attempt reports Windows' real error.
            return true;
        }
    }

    private async Task<List<(SystemAction Action, SystemActionState State)>> ReadActionsAsync(TweakDefinition tweak, CancellationToken cancellationToken)
    {
        var list = new List<(SystemAction, SystemActionState)>();
        if (_actions is null)
        {
            return list;
        }

        foreach (var action in tweak.SystemActions)
        {
            list.Add((action, await _actions.ReadAsync(action, cancellationToken).ConfigureAwait(false)));
        }

        return list;
    }

    private async Task RestoreActionsAsync(List<(SystemAction Action, SystemActionState State)> done, CancellationToken cancellationToken)
    {
        for (var i = done.Count - 1; i >= 0; i--)
        {
            var (action, state) = done[i];
            var error = await _actions!.RestoreAsync(action, state.Current, CancellationToken.None).ConfigureAwait(false);
            if (error is not null)
            {
                _logger.LogError("Could not put back {Action}: {Error}", action.DisplayText, error);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private TweakBackupEntry CaptureAction(string tweakId, SystemAction action, SystemActionState state)
        => new(tweakId, RegistryHive.CurrentUser, action.BackupKey, string.Empty, state.Current is not null, RegistryValueType.String, state.Current, null, _time.GetLocalNow());

    private TweakBackupEntry Capture(string tweakId, RegistryChange change)
    {
        var read = _registry.Read(change.Hive, change.KeyPath, change.ValueName);
        if (read is { ValueExists: true, Type: null })
        {
            throw new IOException($"{change.DisplayPath} has a type that avgstef cannot save");
        }

        var createdRoot = read.KeyExists ? null : _registry.FindTopmostMissingKey(change.Hive, change.KeyPath);
        return new TweakBackupEntry(
            tweakId,
            change.Hive,
            change.KeyPath,
            change.ValueName,
            read.ValueExists,
            read.ValueExists ? read.Type : null,
            read.ValueExists ? RegistryValueFormat.Store(read.Value) : null,
            createdRoot,
            _time.GetLocalNow());
    }

    private void RestoreEntries(IEnumerable<TweakBackupEntry> entries, bool throwOnError = false)
    {
        // Undo in reverse order, so a key created by an earlier change is deleted after later values inside it.
        foreach (var entry in entries.Reverse())
        {
            if (entry.IsSystemAction)
            {
                continue;
            }

            try
            {
                // What already is as before is not touched, because Windows may refuse any writing in a protected place.
                var isRestored = IsRestored(entry);
                if (entry.ValueExisted && entry.Type is { } type && entry.Value is not null)
                {
                    if (!isRestored)
                    {
                        _registry.Write(entry.Hive, entry.KeyPath, entry.ValueName, type, RegistryValueFormat.Parse(type, entry.Value));
                    }
                }
                else
                {
                    if (!isRestored)
                    {
                        _registry.DeleteValue(entry.Hive, entry.KeyPath, entry.ValueName);
                    }

                    if (entry.CreatedKeyRoot is { } created)
                    {
                        _registry.DeleteEmptyKeys(entry.Hive, entry.KeyPath, created);
                    }
                }
            }
            catch (Exception ex) when (!throwOnError && IsRegistryError(ex))
            {
                _logger.LogError(ex, "Could not restore {Key}\\{Value}", entry.KeyPath, entry.ValueName);
            }
        }
    }

    private bool IsRestored(TweakBackupEntry entry)
    {
        var read = _registry.Read(entry.Hive, entry.KeyPath, entry.ValueName);
        if (!entry.ValueExisted)
        {
            return !read.ValueExists;
        }

        return read.ValueExists && read.Type == entry.Type && string.Equals(RegistryValueFormat.Store(read.Value), entry.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// The entries of <paramref name="snapshot"/> for places without a saved original. A place that already holds the
    /// tweak's own value is left out, because its real original is not known any more.
    /// </summary>
    private static List<TweakBackupEntry> WithoutOriginal(
        List<TweakBackupEntry> snapshot, IReadOnlyList<TweakBackupEntry> existing, List<RegistryChange> changes, List<(SystemAction Action, SystemActionState State)> actions)
    {
        static string Place(TweakBackupEntry e) => $"{e.Hive}|{e.KeyPath}|{e.ValueName}";
        var known = existing.Select(Place).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return snapshot.Where((entry, i) => !known.Contains(Place(entry)) && !(i < changes.Count
            ? entry.ValueExisted && string.Equals(entry.Value, RegistryValueFormat.Store(changes[i].Value), StringComparison.Ordinal)
            : ISystemActionRunner.Matches(actions[i - changes.Count].Action, actions[i - changes.Count].State.Current))).ToList();
    }

    /// <summary>
    /// The backup was only just created for this attempt. When everything is as before, nothing is left to undo, so it goes.
    /// The tweak's own status does not tell: some of its values may have been there all along.
    /// </summary>
    private async Task DeleteBackupIfPutBackAsync(
        TweakDefinition tweak, bool isFirstTime, List<TweakBackupEntry> registrySnapshot, List<(SystemAction Action, SystemActionState State)> actions)
    {
        if (!isFirstTime)
        {
            return; // the originals are from an earlier time and stay
        }

        try
        {
            if (!registrySnapshot.All(IsRestored))
            {
                return;
            }
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            return;
        }

        foreach (var (action, state) in actions)
        {
            var now = await _actions!.ReadAsync(action, CancellationToken.None).ConfigureAwait(false);
            if (now.Error is not null || !SameValue(now.Current, state.Current))
            {
                return;
            }
        }

        await _backups.DeleteAsync(tweak.Id, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>"1" for a single key, "1 (3 keys)" when all agree, "set on 2 of 3 keys" otherwise, "not installed" for none.</summary>
    internal static string Summarise(IReadOnlyList<string> lines, int matched)
    {
        if (lines.Count == 0)
        {
            return "not installed";
        }

        if (lines.Count == 1)
        {
            return lines[0];
        }

        return lines.Distinct(StringComparer.Ordinal).Count() == 1
            ? $"{lines[0]} ({lines.Count} keys)"
            : $"set on {matched} of {lines.Count} keys";
    }

    private static bool SameValue(string? a, string? b)
        => (a is null && b is null) || (a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string Join(string prefix, string name) => prefix.Length == 0 ? name : $"{prefix}\\{name}";

    private static bool IsRegistryError(Exception ex) => ex is UnauthorizedAccessException or SecurityException or IOException;

    private static bool IsRegistryOrStoreError(Exception ex) => IsRegistryError(ex) || ex is InvalidOperationException || ex is System.Data.Common.DbException;
}
