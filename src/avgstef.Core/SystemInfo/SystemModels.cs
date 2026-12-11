using System.Globalization;

namespace avgstef.Core.SystemInfo;

public sealed record OperatingSystemInfo(
    string ProductName,
    string Edition,
    string DisplayVersion,
    int BuildNumber,
    int UpdateBuildRevision,
    string Architecture)
{
    public bool IsWindows11 => BuildNumber >= WindowsCompatibility.Windows11FirstBuild;

    public string BuildLabel => UpdateBuildRevision > 0
        ? string.Create(CultureInfo.InvariantCulture, $"{BuildNumber}.{UpdateBuildRevision}")
        : BuildNumber.ToString(CultureInfo.InvariantCulture);
}

public sealed record ProcessorInfo(string Name, int LogicalProcessorCount);

public sealed record MemoryStatus(ulong TotalBytes, ulong AvailableBytes)
{
    public ulong UsedBytes => AvailableBytes >= TotalBytes ? 0 : TotalBytes - AvailableBytes;

    public double UsagePercent => TotalBytes == 0 ? 0 : UsedBytes * 100.0 / TotalBytes;
}

public sealed record DriveSnapshot(string RootPath, string VolumeLabel, string FileSystem, long TotalBytes, long FreeBytes)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);

    public double UsagePercent => TotalBytes <= 0 ? 0 : UsedBytes * 100.0 / TotalBytes;

    public double FreePercent => TotalBytes <= 0 ? 0 : FreeBytes * 100.0 / TotalBytes;
}

public enum BatteryPresence
{
    Unknown,
    NotPresent,
    Present,
}

public sealed record BatteryStatus(BatteryPresence Presence, int? ChargePercent, bool? IsOnAcPower, bool IsCharging)
{
    public static BatteryStatus UnknownStatus { get; } = new(BatteryPresence.Unknown, null, null, false);

    public static BatteryStatus NoBattery { get; } = new(BatteryPresence.NotPresent, null, null, false);
}

public sealed record NetworkThroughput(double ReceivedBytesPerSecond, double SentBytesPerSecond);

/// <summary>
/// One live reading. A null member means the value could not be measured for this sample
/// (for example, CPU usage needs two samples before it can be computed).
/// </summary>
public sealed record PerformanceSample(
    DateTimeOffset Timestamp,
    double? CpuUsagePercent,
    MemoryStatus? Memory,
    NetworkThroughput? Network,
    BatteryStatus Battery);
