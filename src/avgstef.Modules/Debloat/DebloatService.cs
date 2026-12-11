using avgstef.Core.Debloat;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Debloat;

public sealed record DebloatResult(bool Succeeded, string Message);

/// <summary>
/// Finds removable preinstalled apps, protects essential and depended-upon packages, removes apps for the current user
/// with verification, records each removal, and restores removed apps when their files are still on the PC.
/// </summary>
public sealed class DebloatService
{
    private readonly IAppxManager _appx;
    private readonly IAppRemovalStore _store;
    private readonly ILogger<DebloatService> _logger;
    private readonly TimeProvider _time;

    public DebloatService(IAppxManager appx, IAppRemovalStore store, ILogger<DebloatService> logger, TimeProvider time)
    {
        _appx = appx ?? throw new ArgumentNullException(nameof(appx));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public async Task<IReadOnlyList<DebloatCandidate>> AnalyzeAsync(CancellationToken cancellationToken = default)
    {
        var packages = await _appx.GetInstalledAsync(cancellationToken).ConfigureAwait(false);
        return Analyze(packages);
    }

    public static IReadOnlyList<DebloatCandidate> Analyze(IReadOnlyList<AppxPackageInfo> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);

        // Reverse dependencies: which installed packages need this one.
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in packages)
        {
            foreach (var dependency in package.Dependencies)
            {
                if (!dependents.TryGetValue(dependency, out var list))
                {
                    dependents[dependency] = list = [];
                }

                list.Add(package.Name);
            }
        }

        return packages
            .Where(p => !p.IsFramework)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Select(p =>
            {
                var needs = dependents.TryGetValue(p.FullName, out var d) ? d.Distinct(StringComparer.OrdinalIgnoreCase).ToList() : [];
                var reason = BloatCatalog.FindProtectionReason(p.Name)
                             ?? (p.NonRemovable ? "Windows marks this package as non-removable" : null)
                             ?? (string.Equals(p.SignatureKind, "System", StringComparison.OrdinalIgnoreCase) ? "Part of Windows" : null)
                             ?? (needs.Count > 0 ? $"Other apps depend on it: {string.Join(", ", needs)}" : null);
                return new DebloatCandidate(p, BloatCatalog.FindRecommendation(p.Name), reason, needs);
            })
            .OrderBy(c => c.IsProtected)
            .ThenBy(c => c.Recommendation?.Level ?? BloatLevel.Aggressive + 1)
            .ThenBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static IEnumerable<DebloatCandidate> ForPreset(IEnumerable<DebloatCandidate> candidates, BloatLevel level)
        => candidates.Where(c => c.IsRecommended && c.Recommendation!.Level <= level);

    public async Task<DebloatResult> RemoveAsync(DebloatCandidate candidate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.IsProtected)
        {
            return new DebloatResult(false, $"{candidate.DisplayName} is protected: {candidate.ProtectionReason}.");
        }

        var package = candidate.Package;
        var result = await _appx.RemoveAsync(package.FullName, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var error = FirstLine(result.Error) ?? $"PowerShell exited with code {result.ExitCode}.";
            _logger.LogWarning("Removing {Package} failed: {Error}", package.FullName, error);
            return new DebloatResult(false, $"{candidate.DisplayName} was not removed: {error}");
        }

        var stillInstalled = (await _appx.GetInstalledAsync(cancellationToken).ConfigureAwait(false))
            .Any(p => string.Equals(p.FullName, package.FullName, StringComparison.OrdinalIgnoreCase));
        if (stillInstalled)
        {
            return new DebloatResult(false, $"Windows reported success, but {candidate.DisplayName} is still installed.");
        }

        await _store.AddAsync(new AppRemovalRecord(0, _time.GetLocalNow(), package.Name, package.FullName, candidate.DisplayName, package.InstallLocation, false), cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Removed {Package}", package.FullName);
        return new DebloatResult(true, $"{candidate.DisplayName} removed and verified. You can restore it from avgstef or the Microsoft Store.");
    }

    public async Task<DebloatResult> RestoreAsync(AppRemovalRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        var manifest = string.IsNullOrWhiteSpace(record.InstallLocation) ? null : Path.Combine(record.InstallLocation, "AppxManifest.xml");
        if (manifest is null || !File.Exists(manifest))
        {
            return new DebloatResult(false, $"The files for {record.DisplayName} are no longer on this PC. Reinstall it from the Microsoft Store.");
        }

        var result = await _appx.RegisterAsync(manifest, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return new DebloatResult(false, $"{record.DisplayName} could not be restored: {FirstLine(result.Error) ?? "unknown error"}. Reinstall it from the Microsoft Store.");
        }

        var installed = (await _appx.GetInstalledAsync(cancellationToken).ConfigureAwait(false))
            .Any(p => string.Equals(p.Name, record.PackageName, StringComparison.OrdinalIgnoreCase));
        if (!installed)
        {
            return new DebloatResult(false, $"Windows reported success, but {record.DisplayName} is not installed. Reinstall it from the Microsoft Store.");
        }

        await _store.MarkRestoredAsync(record.Id, cancellationToken).ConfigureAwait(false);
        return new DebloatResult(true, $"{record.DisplayName} restored and verified.");
    }

    public Task<IReadOnlyList<AppRemovalRecord>> GetRemovedAsync(CancellationToken cancellationToken = default)
        => _store.GetRemovedAsync(cancellationToken);

    private static string? FirstLine(string text)
        => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
}
