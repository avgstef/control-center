namespace avgstef.Core.Drivers;

/// <summary>An installed driver as Windows reports it (Win32_PnPSignedDriver). Read-only.</summary>
public sealed record DriverInfo(
    string DeviceName,
    string DeviceClass,
    string? Manufacturer,
    string? Provider,
    string? Version,
    DateTimeOffset? Date,
    string? InfName,
    bool? IsSigned,
    string? HardwareId,
    string? DeviceId)
{
    /// <summary>True for Microsoft's in-box drivers, which update through Windows Update.</summary>
    public bool IsInbox => string.Equals(Provider, "Microsoft", StringComparison.OrdinalIgnoreCase);

    public int? AgeYears(DateTimeOffset now) => Date is { } date ? (int)((now - date).TotalDays / 365.25) : null;
}

/// <summary>A device Windows reports a problem for (Device Manager's yellow triangle).</summary>
public sealed record ProblemDevice(string Name, string DeviceClass, string? DeviceId, string? HardwareId, int ErrorCode)
{
    public string Problem => DeviceProblems.Describe(ErrorCode);

    public bool IsMissingDriver => DeviceProblems.IsMissingDriver(ErrorCode);

    public bool IsDisabled => ErrorCode == 22;
}

public interface IDriverInventory
{
    Task<IReadOnlyList<DriverInfo>> GetDriversAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProblemDevice>> GetProblemDevicesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Device Manager problem codes (CM_PROB_*) in plain language.</summary>
public static class DeviceProblems
{
    public static bool IsMissingDriver(int code) => code is 1 or 18 or 28 or 31 or 37 or 39 or 40;

    public static string Describe(int code) => code switch
    {
        1 => "Not configured correctly. A driver may be missing.",
        3 => "The driver may be damaged, or Windows is low on memory.",
        10 => "The device cannot start.",
        12 => "Not enough free resources for this device.",
        14 => "Needs a restart to work properly.",
        18 => "The driver needs to be reinstalled.",
        19 => "Configuration information in the registry is damaged.",
        21 => "Windows is removing this device.",
        22 => "The device is disabled.",
        24 => "The device is not present or not working properly.",
        28 => "No driver is installed.",
        29 => "Disabled by the firmware (BIOS/UEFI).",
        31 => "Windows cannot load the driver.",
        32 => "The driver's service is disabled.",
        37 => "The driver failed to initialise.",
        39 => "The driver is missing or damaged.",
        40 => "The driver's registry information is missing or damaged.",
        41 => "The driver loaded but cannot find the hardware.",
        43 => "Windows stopped this device because it reported problems.",
        45 => "The device is not connected right now.",
        47 => "Prepared for safe removal.",
        48 => "Blocked because of known compatibility problems.",
        52 => "Windows cannot verify the driver's digital signature.",
        _ => $"Windows reports problem code {code}.",
    };
}
