namespace avgstef.Core.SystemInfo;

public sealed record ProcessorDetail(
    string Name,
    string? Manufacturer,
    int? PhysicalCores,
    int LogicalProcessors,
    int? MaxClockMHz,
    int? L2CacheKB,
    int? L3CacheKB);

/// <param name="DedicatedMemoryMayBeCapped">True when the memory size came from WMI's 32-bit AdapterRAM field, which stops at 4 GB.</param>
public sealed record GraphicsAdapter(
    string Name,
    string? DriverVersion,
    DateTime? DriverDate,
    ulong? DedicatedMemoryBytes,
    bool DedicatedMemoryMayBeCapped,
    string? CurrentMode);

/// <param name="SpeedMTs">The speed in use.</param>
/// <param name="RatedMTs">The speed the module reports for itself; many boards repeat the one in use here.</param>
/// <param name="Bank">The board's own name for the bank, for example "CHANNEL A".</param>
public sealed record MemoryModule(string Slot, ulong CapacityBytes, int? SpeedMTs, string? Manufacturer, string? PartNumber, int? RatedMTs = null, string? Bank = null);

public enum DiskMediaType
{
    Unknown,
    Hdd,
    Ssd,
    Scm,
}

public enum DiskHealth
{
    Unknown,
    Healthy,
    Warning,
    Unhealthy,
}

/// <summary>Drive self-reported counters; each is null when the drive or Windows does not report it.</summary>
public sealed record DiskReliability(int? TemperatureCelsius, int? WearPercent, ulong? PowerOnHours, ulong? ReadErrors)
{
    public bool HasAny => TemperatureCelsius is not null || WearPercent is not null || PowerOnHours is not null || ReadErrors is not null;
}

public sealed record PhysicalDiskInfo(string Model, DiskMediaType MediaType, string BusType, ulong SizeBytes, DiskHealth Health, DiskReliability? Reliability = null);

public sealed record SystemIdentity(
    string? Manufacturer,
    string? Model,
    string? BiosVersion,
    DateTimeOffset? InstallDate,
    DateTimeOffset? LastBoot);

/// <summary>
/// A one-time snapshot of the hardware. Sections that could not be read are empty and explained in <see cref="Warnings"/>;
/// nothing is filled in with guesses.
/// </summary>
public sealed record HardwareInventory(
    ProcessorDetail Processor,
    IReadOnlyList<GraphicsAdapter> Graphics,
    IReadOnlyList<MemoryModule> MemoryModules,
    IReadOnlyList<PhysicalDiskInfo> Disks,
    SystemIdentity System,
    IReadOnlyList<string> Warnings,
    DateTimeOffset CollectedAt);

/// <summary>Collects a hardware inventory. Read-only and relatively slow (WMI), so callers should cache the result.</summary>
public interface IHardwareInventoryProvider
{
    Task<HardwareInventory> CollectAsync(CancellationToken cancellationToken = default);
}

/// <summary>Maps the numeric codes reported by the Windows Storage WMI provider (MSFT_PhysicalDisk).</summary>
public static class StorageCodes
{
    public static DiskMediaType ToMediaType(int code) => code switch
    {
        3 => DiskMediaType.Hdd,
        4 => DiskMediaType.Ssd,
        5 => DiskMediaType.Scm,
        _ => DiskMediaType.Unknown,
    };

    public static DiskHealth ToHealth(int code) => code switch
    {
        0 => DiskHealth.Healthy,
        1 => DiskHealth.Warning,
        2 => DiskHealth.Unhealthy,
        _ => DiskHealth.Unknown,
    };

    public static string ToBusType(int code) => code switch
    {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "IEEE 1394",
        5 => "SSA",
        6 => "Fibre Channel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        15 => "File-backed virtual",
        16 => "Storage Spaces",
        17 => "NVMe",
        _ => "Unknown",
    };

    public static string Describe(DiskMediaType type) => type switch
    {
        DiskMediaType.Hdd => "Hard disk (HDD)",
        DiskMediaType.Ssd => "Solid-state (SSD)",
        DiskMediaType.Scm => "Storage-class memory",
        _ => "Not reported",
    };
}
