using System.Globalization;
using avgstef.Core.Changes;
using avgstef.Core.Configuration;
using avgstef.Core.Debloat;
using avgstef.Core.Gaming;
using avgstef.Core.Maintenance;
using avgstef.Core.Optimization;
using avgstef.Core.Personalization;
using avgstef.Modules.Debloat;
using avgstef.Modules.Gaming;
using avgstef.Modules.Optimization;
using avgstef.Modules.Personalization;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Changes;

/// <summary>The list of changes in <c>changes.json</c>.</summary>
public sealed class ChangeHistoryStore(IAppPaths paths, ILogger<ChangeHistoryStore> logger) : JsonStore<ChangeHistory>(paths, "changes.json", logger)
{
    protected override ChangeHistory Copy(ChangeHistory value) => new() { Entries = value.Entries.Select(e => e.Clone()).ToList() };

    protected override void Repair(ChangeHistory value) => value.Normalize();
}

/// <param name="NeedsRestart">Windows shows the original only after a restart.</param>
public sealed record UndoResult(bool Succeeded, string Message, bool NeedsRestart = false);

/// <summary>
/// Everything avgstef changed on this PC in one list, whichever page it was done on, with one way back for each entry.
/// Tweaks and removed apps keep their own records, so the list follows those; the other kinds are noted here.
/// </summary>
public sealed class ChangeLedger
{
    private const string Wallpaper = "wallpaper";

    private readonly ChangeHistoryStore _store;
    private readonly TweakEngine _engine;
    private readonly ITweakBackupStore _backups;
    private readonly DebloatService _debloat;
    private readonly PersonalizationService _look;
    private readonly IStartupManager _startup;
    private readonly IDnsSwitcher _dns;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ChangeLedger(
        ChangeHistoryStore store,
        TweakEngine engine,
        ITweakBackupStore backups,
        DebloatService debloat,
        PersonalizationService look,
        IStartupManager startup,
        IDnsSwitcher dns,
        TimeProvider time)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _debloat = debloat ?? throw new ArgumentNullException(nameof(debloat));
        _look = look ?? throw new ArgumentNullException(nameof(look));
        _startup = startup ?? throw new ArgumentNullException(nameof(startup));
        _dns = dns ?? throw new ArgumentNullException(nameof(dns));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _look.Changed += (_, change) => Note(ChangeKind.WindowsLook, change.OptionId, change.Title, change.Before, change.After, change.BeforeText, change.AfterText);
    }

    /// <summary>All changes, newest first, brought up to date with what the pages did in the meantime.</summary>
    public async Task<IReadOnlyList<ChangeEntry>> ReadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await FollowAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        return _store.Current.Entries;
    }

    public void NoteStartup(StartupItem item, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(item);
        Note(ChangeKind.StartupApp, Key(item), item.Name, enabled ? "off" : "on", enabled ? "on" : "off", enabled ? "did not start with Windows" : "started with Windows", enabled ? "starts with Windows" : "does not");
    }

    public void NoteDns(AdapterDns before, IReadOnlyList<string> now)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        static string Text(IReadOnlyList<string> v4) => v4.Count == 0 ? "your router" : DnsServices.Of(v4)?.Name ?? string.Join(", ", v4);
        Note(ChangeKind.Dns, before.Name, $"DNS of {before.Name}", string.Join(';', before.V4) + "|" + string.Join(';', before.V6), string.Join(';', now), Text(before.V4), Text(now));
    }

    /// <summary>Puts one change back and says how it went. Nothing is taken from the list itself except its name.</summary>
    public async Task<UndoResult> UndoAsync(ChangeEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var result = entry.Kind switch
        {
            ChangeKind.Tweak => await UndoTweakAsync(entry, cancellationToken).ConfigureAwait(false),
            ChangeKind.RemovedApp => await UndoAppAsync(entry, cancellationToken).ConfigureAwait(false),
            ChangeKind.WindowsLook => await UndoLookAsync(entry, cancellationToken).ConfigureAwait(false),
            ChangeKind.StartupApp => await Task.Run(() => UndoStartup(entry), cancellationToken).ConfigureAwait(false),
            ChangeKind.Dns => await UndoDnsAsync(entry, cancellationToken).ConfigureAwait(false),
            _ => new UndoResult(false, "This change is from another version of avgstef."),
        };
        if (result.Succeeded)
        {
            _store.Update(h => Close(h.Entries.FirstOrDefault(e => e.Id == entry.Id)));
        }

        return result;
    }

    /// <summary>The changes made since a moment go back by themselves at the given time.</summary>
    public async Task<int> TryUntilAsync(IReadOnlyCollection<string> tweaks, DateTimeOffset until, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tweaks);
        await ReadAsync(cancellationToken).ConfigureAwait(false);
        var count = 0;
        _store.Update(h =>
        {
            foreach (var entry in h.Entries.Where(e => e.IsActive && e.Kind == ChangeKind.Tweak && tweaks.Contains(e.Target)))
            {
                entry.Until = until;
                count++;
            }
        });
        return count;
    }

    /// <summary>A trial was a success: the changes stay.</summary>
    public void Keep(IReadOnlyCollection<string> ids) => _store.Update(h =>
    {
        foreach (var entry in h.Entries.Where(e => ids.Contains(e.Id)))
        {
            entry.Until = null;
        }
    });

    private async Task FollowAsync(CancellationToken cancellationToken)
    {
        var known = _store.Current.Entries.Where(e => e.IsActive).ToList();
        var added = new List<ChangeEntry>();
        var gone = new HashSet<string>(StringComparer.Ordinal);

        var tweaks = await _backups.GetTweakIdsWithBackupAsync(cancellationToken).ConfigureAwait(false);
        gone.UnionWith(known.Where(e => e.Kind == ChangeKind.Tweak && !tweaks.Contains(e.Target)).Select(e => e.Id));
        foreach (var id in tweaks.Where(id => !known.Any(e => e.Kind == ChangeKind.Tweak && e.Target == id)))
        {
            var saved = await _backups.GetAsync(id, cancellationToken).ConfigureAwait(false);
            var tweak = TweakCatalog.All.FirstOrDefault(t => t.Id == id);
            added.Add(new ChangeEntry
            {
                Kind = ChangeKind.Tweak,
                Target = id,
                Name = tweak?.Name ?? id,
                Detail = tweak is null ? "From another version of avgstef" : Describe(tweak, saved),
                At = saved.Count == 0 ? _time.GetLocalNow() : saved.Min(s => s.SavedAt),
            });
        }

        var apps = await _debloat.GetRemovedAsync(cancellationToken).ConfigureAwait(false);
        static string AppKey(AppRemovalRecord record) => record.Id.ToString(CultureInfo.InvariantCulture);
        gone.UnionWith(known.Where(e => e.Kind == ChangeKind.RemovedApp && !apps.Any(a => !a.Restored && AppKey(a) == e.Target)).Select(e => e.Id));
        added.AddRange(apps.Where(a => !a.Restored && !known.Any(e => e.Kind == ChangeKind.RemovedApp && e.Target == AppKey(a))).Select(a => new ChangeEntry
        {
            Kind = ChangeKind.RemovedApp,
            Target = AppKey(a),
            Name = a.DisplayName,
            Detail = "Preinstalled app, removed",
            At = a.Timestamp,
        }));

        if (added.Count > 0 || gone.Count > 0)
        {
            _store.Update(h =>
            {
                foreach (var entry in h.Entries.Where(e => gone.Contains(e.Id)))
                {
                    Close(entry);
                }

                h.Entries.AddRange(added);
            });
        }
    }

    /// <summary>For a single value: what it was and what it is now. For more, how many there are.</summary>
    private static string Describe(TweakDefinition tweak, IReadOnlyList<TweakBackupEntry> saved)
    {
        var values = saved.Where(s => !s.IsSystemAction).ToList();
        if (values.Count == 1 && saved.Count == 1 && tweak.Changes.FirstOrDefault(c => string.Equals(c.ValueName, values[0].ValueName, StringComparison.OrdinalIgnoreCase)) is { } change)
        {
            return $"{tweak.Category}: was {(values[0].ValueExisted ? values[0].Value ?? "something else" : "not set")}, now {RegistryValueFormat.Format(change.Value)}";
        }

        return saved.Count == 1 ? tweak.Category : $"{tweak.Category}: {saved.Count.ToString(CultureInfo.CurrentCulture)} values";
    }

    /// <summary>Notes a change that nobody else remembers. The first original is kept until it is back.</summary>
    private void Note(ChangeKind kind, string target, string name, string? before, string after, string beforeText, string afterText) => _store.Update(h =>
    {
        var open = h.Entries.FirstOrDefault(e => e.IsActive && e.Kind == kind && string.Equals(e.Target, target, StringComparison.OrdinalIgnoreCase));
        if (open is null)
        {
            h.Entries.Insert(0, new ChangeEntry { Kind = kind, Target = target, Name = name, Before = before, Detail = $"Was {beforeText}, now {afterText}", At = _time.GetLocalNow() });
            return;
        }

        var original = kind == ChangeKind.Dns ? open.Before?.Split('|')[0] : open.Before;
        if (string.Equals(original, after, StringComparison.OrdinalIgnoreCase))
        {
            Close(open);
            return;
        }

        var was = open.Detail.Split(", now ")[0];
        open.Detail = $"{was}, now {afterText}";
        open.At = _time.GetLocalNow();
    });

    private void Close(ChangeEntry? entry)
    {
        if (entry is { UndoneAt: null })
        {
            entry.UndoneAt = _time.GetLocalNow();
            entry.Until = null;
        }
    }

    private async Task<UndoResult> UndoTweakAsync(ChangeEntry entry, CancellationToken cancellationToken)
    {
        if (TweakCatalog.All.FirstOrDefault(t => t.Id == entry.Target) is not { } tweak)
        {
            return new UndoResult(false, $"{entry.Name}: this change is from another version of avgstef, which knows how to undo it.");
        }

        var result = await _engine.RevertAsync(tweak, cancellationToken).ConfigureAwait(false);
        return new UndoResult(result.Succeeded, result.Message, result.Succeeded && tweak.Effect == TweakEffect.Restart);
    }

    private async Task<UndoResult> UndoAppAsync(ChangeEntry entry, CancellationToken cancellationToken)
    {
        var record = (await _debloat.GetRemovedAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Id.ToString(CultureInfo.InvariantCulture) == entry.Target);
        if (record is null)
        {
            return new UndoResult(false, $"{entry.Name}: there is no record of this app any more. Install it from the Microsoft Store.");
        }

        var result = await _debloat.RestoreAsync(record, cancellationToken).ConfigureAwait(false);
        return new UndoResult(result.Succeeded, result.Message);
    }

    private async Task<UndoResult> UndoLookAsync(ChangeEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Before is null)
        {
            return new UndoResult(false, $"{entry.Name}: Windows had a value that avgstef does not know, so it cannot be put back. Choose one on the Windows look page.");
        }

        var result = entry.Target == Wallpaper
            ? await _look.SetWallpaperAsync(entry.Before, cancellationToken).ConfigureAwait(false)
            : await _look.ApplyChoiceAsync(entry.Target, entry.Before, cancellationToken).ConfigureAwait(false);
        return new UndoResult(result.Succeeded, result.Succeeded ? $"{entry.Name}: put back." : string.Join(" ", result.Failed), false);
    }

    private UndoResult UndoStartup(ChangeEntry entry)
    {
        if (_startup.List().FirstOrDefault(i => string.Equals(Key(i), entry.Target, StringComparison.OrdinalIgnoreCase)) is not { } item)
        {
            return new UndoResult(false, $"{entry.Name}: this app has no startup entry any more, so there is nothing to put back.");
        }

        var result = _startup.SetEnabled(item, entry.Before == "on");
        return new UndoResult(result.Succeeded, result.Message);
    }

    private async Task<UndoResult> UndoDnsAsync(ChangeEntry entry, CancellationToken cancellationToken)
    {
        if (_dns.Read() is not { } adapter || !string.Equals(adapter.Name, entry.Target, StringComparison.OrdinalIgnoreCase))
        {
            return new UndoResult(false, $"{entry.Name}: this connection is not in use now. Connect it first.");
        }

        var parts = (entry.Before ?? string.Empty).Split('|');
        static List<string> Addresses(string? text) => (text ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).Where(a => System.Net.IPAddress.TryParse(a, out _)).ToList();
        var error = await _dns.SetAsync(adapter.Name, Addresses(parts[0]), adapter.HasV6 || adapter.V6.Count > 0 ? Addresses(parts.ElementAtOrDefault(1)) : null, cancellationToken).ConfigureAwait(false);
        return new UndoResult(error is null, error ?? $"{entry.Name}: the old servers are back.");
    }

    private static string Key(StartupItem item) => $"{item.Location}:{item.Name}";
}
