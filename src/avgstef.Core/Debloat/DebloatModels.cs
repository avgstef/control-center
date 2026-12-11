using avgstef.Core.Software;

namespace avgstef.Core.Debloat;

/// <summary>An installed Microsoft Store (AppX/MSIX) package for the current user.</summary>
public sealed record AppxPackageInfo(
    string Name,
    string FullName,
    string? Publisher,
    string? Version,
    string? InstallLocation,
    bool IsFramework,
    bool NonRemovable,
    string? SignatureKind,
    IReadOnlyList<string> Dependencies);

public interface IAppxManager
{
    Task<IReadOnlyList<AppxPackageInfo>> GetInstalledAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes the package for the current user only.</summary>
    Task<ProcessResult> RemoveAsync(string packageFullName, CancellationToken cancellationToken = default);

    /// <summary>Re-registers a package from its manifest (restores a removed app whose files are still on disk).</summary>
    Task<ProcessResult> RegisterAsync(string manifestPath, CancellationToken cancellationToken = default);
}

public enum BloatLevel
{
    Minimal,
    Balanced,
    Aggressive,
}

/// <param name="NamePattern">Package name, or a prefix ending in '*'.</param>
public sealed record BloatDefinition(string NamePattern, string DisplayName, string Category, BloatLevel Level, string Note)
{
    public bool Matches(string packageName) => NamePattern.EndsWith('*')
        ? packageName.StartsWith(NamePattern[..^1], StringComparison.OrdinalIgnoreCase)
        : string.Equals(packageName, NamePattern, StringComparison.OrdinalIgnoreCase);
}

public sealed record DebloatCandidate(
    AppxPackageInfo Package,
    BloatDefinition? Recommendation,
    string? ProtectionReason,
    IReadOnlyList<string> Dependents)
{
    public bool IsProtected => ProtectionReason is not null;

    public bool IsRecommended => Recommendation is not null && !IsProtected;

    public string DisplayName => Recommendation?.DisplayName ?? Package.Name;
}

public sealed record AppRemovalRecord(
    long Id,
    DateTimeOffset Timestamp,
    string PackageName,
    string PackageFullName,
    string DisplayName,
    string? InstallLocation,
    bool Restored);

public interface IAppRemovalStore
{
    Task<long> AddAsync(AppRemovalRecord record, CancellationToken cancellationToken = default);

    /// <summary>Removed apps that have not been restored, newest first.</summary>
    Task<IReadOnlyList<AppRemovalRecord>> GetRemovedAsync(CancellationToken cancellationToken = default);

    Task MarkRestoredAsync(long id, CancellationToken cancellationToken = default);
}
