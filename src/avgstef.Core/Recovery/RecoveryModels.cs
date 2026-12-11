using avgstef.Core.Configuration;
using avgstef.Core.Results;

namespace avgstef.Core.Recovery;

public sealed record RestorePoint(long SequenceNumber, string Description, DateTimeOffset? Created);

public sealed record RestorePointStatus(bool CanRead, string Message, IReadOnlyList<RestorePoint> Points)
{
    public RestorePoint? Latest => Points.Count == 0 ? null : Points[0];
}

/// <summary>Windows System Restore. Reading and creating restore points both need administrator rights.</summary>
public interface IRestorePointService
{
    /// <summary>Restore points, newest first.</summary>
    Task<RestorePointStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Asks Windows to create a restore point and checks that a new one actually exists afterwards.</summary>
    Task<OperationResult> CreateAsync(string description, CancellationToken cancellationToken = default);
}

public enum BackupKind
{
    Registry,
    Drivers,
    Snapshot,
}

public sealed record BackupEntry(BackupKind Kind, string Path, DateTimeOffset Created, int ItemCount, long SizeBytes)
{
    public string Title => Kind switch
    {
        BackupKind.Registry => "Registry settings backup",
        BackupKind.Drivers => "Driver backup",
        _ => "Configuration snapshot",
    };
}

/// <summary>avgstef's own configuration at a point in time: settings, applied tweaks and apps it had removed.</summary>
public sealed record ConfigurationSnapshot(
    int Version,
    DateTimeOffset Created,
    string MachineName,
    string WindowsBuild,
    AppSettings Settings,
    IReadOnlyList<string> AppliedTweakIds,
    IReadOnlyList<string> RemovedApps)
{
    public const int CurrentVersion = 1;
}

public sealed record RecoveryResult(bool Succeeded, string Message);
