using System.Management;
using avgstef.Core.Drivers;
using avgstef.WindowsIntegration.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Drivers;

/// <summary>Lists installed drivers and problem devices through WMI. Nothing is changed.</summary>
public sealed class WmiDriverInventory : IDriverInventory
{
    private const string CimScope = @"root\cimv2";
    private readonly ILogger<WmiDriverInventory> _logger;

    public WmiDriverInventory(ILogger<WmiDriverInventory> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<IReadOnlyList<DriverInfo>> GetDriversAsync(CancellationToken cancellationToken = default)
        => Task.Run<IReadOnlyList<DriverInfo>>(() => Guard(() =>
        {
            var drivers = WindowsHardwareInventoryProvider.Query(CimScope,
                "SELECT DeviceName, DeviceClass, Manufacturer, DriverProviderName, DriverVersion, DriverDate, InfName, IsSigned, HardWareID, DeviceID FROM Win32_PnPSignedDriver",
                o => new DriverInfo(
                    WindowsHardwareInventoryProvider.Str(o, "DeviceName") ?? string.Empty,
                    Classify(WindowsHardwareInventoryProvider.Str(o, "DeviceClass")),
                    WindowsHardwareInventoryProvider.Str(o, "Manufacturer"),
                    WindowsHardwareInventoryProvider.Str(o, "DriverProviderName"),
                    WindowsHardwareInventoryProvider.Str(o, "DriverVersion"),
                    WindowsHardwareInventoryProvider.CimDate(o, "DriverDate"),
                    WindowsHardwareInventoryProvider.Str(o, "InfName"),
                    WindowsHardwareInventoryProvider.Value(o, "IsSigned") as bool?,
                    WindowsHardwareInventoryProvider.Str(o, "HardWareID"),
                    WindowsHardwareInventoryProvider.Str(o, "DeviceID")));
            cancellationToken.ThrowIfCancellationRequested();
            _logger.LogInformation("Listed {Count} drivers", drivers.Count);
            return drivers
                .Where(d => d.DeviceName.Length > 0)
                .OrderBy(d => d.DeviceClass, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(d => d.DeviceName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }), cancellationToken);

    public Task<IReadOnlyList<ProblemDevice>> GetProblemDevicesAsync(CancellationToken cancellationToken = default)
        => Task.Run<IReadOnlyList<ProblemDevice>>(() => Guard(() =>
        {
            var devices = WindowsHardwareInventoryProvider.Query(CimScope,
                "SELECT Name, PNPClass, PNPDeviceID, HardwareID, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0",
                o => new ProblemDevice(
                    WindowsHardwareInventoryProvider.Str(o, "Name") ?? "Unknown device",
                    Classify(WindowsHardwareInventoryProvider.Str(o, "PNPClass")),
                    WindowsHardwareInventoryProvider.Str(o, "PNPDeviceID"),
                    (WindowsHardwareInventoryProvider.Value(o, "HardwareID") as string[])?.FirstOrDefault(),
                    WindowsHardwareInventoryProvider.Int(o, "ConfigManagerErrorCode") ?? 0));
            cancellationToken.ThrowIfCancellationRequested();
            // Code 45 (not connected) is normal for unplugged devices and is not a problem worth showing.
            return devices.Where(d => d.ErrorCode is not (0 or 45)).ToList();
        }), cancellationToken);

    /// <summary>Turns WMI failures into InvalidOperationException with Windows' message, so callers need no WMI types.</summary>
    private IReadOnlyList<T> Guard<T>(Func<List<T>> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException)
        {
            _logger.LogWarning(ex, "WMI query failed");
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    private static string Classify(string? deviceClass)
        => string.IsNullOrWhiteSpace(deviceClass) ? "Other" : deviceClass.Trim().ToUpperInvariant() switch
        {
            "DISPLAY" => "Display",
            "NET" => "Network",
            "MEDIA" => "Sound",
            "AUDIOENDPOINT" => "Audio endpoints",
            "USB" => "USB",
            "HIDCLASS" => "Input (HID)",
            "KEYBOARD" => "Keyboards",
            "MOUSE" => "Mice",
            "DISKDRIVE" => "Disk drives",
            "SCSIADAPTER" => "Storage controllers",
            "HDC" => "Storage controllers",
            "BLUETOOTH" => "Bluetooth",
            "SYSTEM" => "System devices",
            "PROCESSOR" => "Processors",
            "MONITOR" => "Monitors",
            "PRINTQUEUE" => "Printers",
            "PRINTER" => "Printers",
            "CAMERA" => "Cameras",
            "IMAGE" => "Cameras",
            "BIOMETRIC" => "Biometric",
            "FIRMWARE" => "Firmware",
            "SOFTWAREDEVICE" => "Software devices",
            "SOFTWARECOMPONENT" => "Software components",
            "VOLUME" => "Volumes",
            "VOLUMESNAPSHOT" => "Volumes",
            "COMPUTER" => "Computer",
            "SECURITYDEVICES" => "Security devices",
            _ => deviceClass.Trim(),
        };
}
