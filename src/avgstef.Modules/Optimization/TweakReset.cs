using avgstef.Core.Optimization;

namespace avgstef.Modules.Optimization;

/// <summary>What became of one change when everything was taken back.</summary>
public sealed record ResetStep(string Id, string Name, TweakResult Result, bool NeedsRestart);

/// <summary>Takes back every tweak that has a saved original: for the uninstaller and for "undo everything".</summary>
public sealed class TweakReset
{
    private readonly TweakEngine _engine;
    private readonly ITweakBackupStore _backups;
    private readonly IReadOnlyList<TweakDefinition> _catalog;

    public TweakReset(TweakEngine engine, ITweakBackupStore backups, IReadOnlyList<TweakDefinition>? catalog = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _catalog = catalog ?? TweakCatalog.All;
    }

    /// <summary>How many tweaks still have a saved original.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
        => (await _backups.GetTweakIdsWithBackupAsync(cancellationToken).ConfigureAwait(false)).Count;

    /// <summary>The last change is taken back first. One that fails keeps its original and does not stop the others.</summary>
    public async Task<IReadOnlyList<ResetStep>> UndoAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var changes = new List<(string Id, DateTimeOffset At)>();
        foreach (var id in await _backups.GetTweakIdsWithBackupAsync(cancellationToken).ConfigureAwait(false))
        {
            var entries = await _backups.GetAsync(id, cancellationToken).ConfigureAwait(false);
            changes.Add((id, entries.Count == 0 ? DateTimeOffset.MinValue : entries.Max(e => e.SavedAt)));
        }

        var steps = new List<ResetStep>();
        foreach (var (id, _) in changes.OrderByDescending(c => c.At))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_catalog.FirstOrDefault(t => t.Id == id) is not { } tweak)
            {
                steps.Add(new ResetStep(id, id, new TweakResult(false, "This change is from another version of avgstef, which knows how to undo it."), false));
                continue;
            }

            progress?.Report(tweak.Name);
            var result = await _engine.RevertAsync(tweak, cancellationToken).ConfigureAwait(false);
            steps.Add(new ResetStep(id, tweak.Name, result, result.Succeeded && tweak.Effect == TweakEffect.Restart));
        }

        return steps;
    }
}
