using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace avgstef.WindowsIntegration.SystemInfo;

/// <summary>
/// Reads the hardware inventory through WMI and the registry. Read-only. Each section is collected independently:
/// if one fails, it is left empty, a warning explains why, and the rest is still returned.
/// </summary>
public sealed class WindowsHardwareInventoryProvider : IHardwareInventoryProvider
{
    private const string CimScope = @"root\cimv2";
    private const string StorageScope = @"root\Microsoft\Windows\Storage";
    private const string DisplayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<WindowsHardwareInventoryProvider> _logger;
    private readonly TimeProvider _time;

    public WindowsHardwareInventoryProvider(ISystemInfoProvider systemInfo, ILogger<WindowsHardwareInventoryProvider> logger, TimeProvider time)
    {
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public Task<HardwareInventory> CollectAsync(CancellationToken cancellationToken = default)
        => Task.Run(() => Collect(cancellationToken), cancellationToken);

    private HardwareInventory Collect(CancellationToken cancellationToken)
    {
        var warnings = new List<string>();

        var processor = Section("processor", warnings, ReadProcessor) ?? FallbackProcessor();
        cancellationToken.ThrowIfCancellationRequested();
        var graphics = Section("graphics adapters", warnings, ReadGraphics) ?? [];
        cancellationToken.ThrowIfCancellationRequested();
        var memory = Section("memory modules", warnings, ReadMemoryModules) ?? [];
        cancellationToken.ThrowIfCancellationRequested();
        var disks = Section("physical disks", warnings, ReadDisks) ?? [];
        cancellationToken.ThrowIfCancellationRequested();
        var identity = Section("system identity", warnings, ReadIdentity) ?? new SystemIdentity(null, null, null, null, null);

        return new HardwareInventory(processor, graphics, memory, disks, identity, warnings, _time.GetLocalNow());
    }

    private T? Section<T>(string name, List<string> warnings, Func<T> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not read {HardwareSection}", name);
            warnings.Add($"Windows did not report {name}: {ex.Message}");
            return null;
        }
    }

    private ProcessorDetail FallbackProcessor()
    {
        var basic = _systemInfo.GetProcessor();
        return new ProcessorDetail(basic.Name, null, null, basic.LogicalProcessorCount, null, null, null);
    }

    private ProcessorDetail ReadProcessor()
    {
        var cpus = Query(CimScope,
            "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize FROM Win32_Processor",
            o => new ProcessorDetail(
                Str(o, "Name") ?? "Processor name not reported",
                Str(o, "Manufacturer"),
                Int(o, "NumberOfCores"),
                Int(o, "NumberOfLogicalProcessors") ?? 0,
                Positive(Int(o, "MaxClockSpeed")),
                Positive(Int(o, "L2CacheSize")),
                Positive(Int(o, "L3CacheSize"))));

        if (cpus.Count == 0)
        {
            return FallbackProcessor();
        }

        // Multi-socket systems report one row per socket; combine the counts.
        var first = cpus[0];
        return first with
        {
            PhysicalCores = cpus.All(c => c.PhysicalCores is not null) ? cpus.Sum(c => c.PhysicalCores!.Value) : null,
            LogicalProcessors = Math.Max(cpus.Sum(c => c.LogicalProcessors), Environment.ProcessorCount),
        };
    }

    private IReadOnlyList<GraphicsAdapter> ReadGraphics()
    {
        var registryMemory = ReadAdapterMemoryFromRegistry();
        return Query(CimScope,
            "SELECT Name, DriverVersion, DriverDate, AdapterRAM, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController",
            o =>
            {
                var name = Str(o, "Name") ?? "Unnamed display adapter";
                ulong? memory = registryMemory.TryGetValue(name, out var fromRegistry) ? fromRegistry : null;
                var capped = false;
                if (memory is null && U64(o, "AdapterRAM") is { } adapterRam and > 0)
                {
                    memory = adapterRam;
                    capped = adapterRam >= uint.MaxValue - (1024 * 1024);
                }

                var width = Int(o, "CurrentHorizontalResolution");
                var height = Int(o, "CurrentVerticalResolution");
                var refresh = Int(o, "CurrentRefreshRate");
                string? mode = width > 0 && height > 0
                    ? string.Create(CultureInfo.InvariantCulture, $"{width} × {height}") + (refresh > 1 ? string.Create(CultureInfo.InvariantCulture, $" @ {refresh} Hz") : string.Empty)
                    : null;

                return new GraphicsAdapter(name, Str(o, "DriverVersion"), CimDate(o, "DriverDate")?.DateTime, memory, capped, mode);
            });
    }

    /// <summary>The display class registry key holds the true 64-bit dedicated memory size, keyed by adapter description.</summary>
    private Dictionary<string, ulong> ReadAdapterMemoryFromRegistry()
    {
        var result = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(DisplayClassKey);
            if (classKey is null)
            {
                return result;
            }

            foreach (var subKeyName in classKey.GetSubKeyNames())
            {
                if (!int.TryParse(subKeyName, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    continue;
                }

                try
                {
                    using var adapterKey = classKey.OpenSubKey(subKeyName);
                    var description = adapterKey?.GetValue("DriverDesc") as string;
                    var size = adapterKey?.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long l when l > 0 => (ulong)l,
                        byte[] { Length: 8 } bytes => BitConverter.ToUInt64(bytes, 0),
                        _ => 0UL,
                    };
                    if (!string.IsNullOrWhiteSpace(description) && size > 0)
                    {
                        result[description.Trim()] = size;
                    }
                }
                catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
                {
                    // Some subkeys are restricted; skip them.
                }
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            _logger.LogDebug(ex, "Display adapter registry information is not accessible");
        }

        return result;
    }

    private IReadOnlyList<MemoryModule> ReadMemoryModules()
        => Query(CimScope,
            "SELECT DeviceLocator, BankLabel, Capacity, ConfiguredClockSpeed, Speed, Manufacturer, PartNumber FROM Win32_PhysicalMemory",
            o => new MemoryModule(
                Str(o, "DeviceLocator") ?? "Unknown slot",
                U64(o, "Capacity") ?? 0,
                Positive(Int(o, "ConfiguredClockSpeed")) ?? Positive(Int(o, "Speed")),
                Meaningful(Str(o, "Manufacturer")),
                Meaningful(Str(o, "PartNumber")),
                Positive(Int(o, "Speed")),
                Meaningful(Str(o, "BankLabel"))));

    private IReadOnlyList<PhysicalDiskInfo> ReadDisks()
    {
        var reliability = ReadReliability();
        return Query(StorageScope,
            "SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk",
            o => new PhysicalDiskInfo(
                Str(o, "FriendlyName") ?? "Unnamed disk",
                StorageCodes.ToMediaType(Int(o, "MediaType") ?? 0),
                StorageCodes.ToBusType(Int(o, "BusType") ?? 0),
                U64(o, "Size") ?? 0,
                StorageCodes.ToHealth(Int(o, "HealthStatus") ?? -1),
                Str(o, "DeviceId") is { } id && reliability.TryGetValue(id, out var r) ? r : null));
    }

    /// <summary>
    /// SMART-style counters that Windows exposes through the storage stack. Windows usually only shares them with
    /// administrators, and many drives report only some of them; anything missing stays null rather than guessed.
    /// </summary>
    private Dictionary<string, DiskReliability> ReadReliability()
    {
        try
        {
            return Query(StorageScope,
                    "SELECT DeviceId, Temperature, Wear, PowerOnHours, ReadErrorsTotal FROM MSFT_StorageReliabilityCounter",
                    o => (Id: Str(o, "DeviceId"), Value: new DiskReliability(
                        PositiveOrNull(Int(o, "Temperature")),
                        Int(o, "Wear") is { } wear and >= 0 and <= 100 ? wear : null,
                        U64(o, "PowerOnHours") is { } hours and > 0 ? hours : null,
                        U64(o, "ReadErrorsTotal"))))
                .Where(x => x.Id is not null)
                .GroupBy(x => x.Id!)
                .ToDictionary(g => g.Key, g => g.First().Value);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException or SecurityException)
        {
            _logger.LogDebug(ex, "Disk reliability counters are not available");
            return new Dictionary<string, DiskReliability>();
        }
    }

    private static int? PositiveOrNull(int? value) => value is > 0 and < 150 ? value : null;

    private SystemIdentity ReadIdentity()
    {
        var computer = Query(CimScope, "SELECT Manufacturer, Model FROM Win32_ComputerSystem",
            o => (Manufacturer: Meaningful(Str(o, "Manufacturer")), Model: Meaningful(Str(o, "Model")))).FirstOrDefault();
        var bios = Query(CimScope, "SELECT SMBIOSBIOSVersion FROM Win32_BIOS", o => Str(o, "SMBIOSBIOSVersion")).FirstOrDefault();
        var os = Query(CimScope, "SELECT InstallDate, LastBootUpTime FROM Win32_OperatingSystem",
            o => (Installed: CimDate(o, "InstallDate"), Boot: CimDate(o, "LastBootUpTime"))).FirstOrDefault();

        return new SystemIdentity(computer.Manufacturer, computer.Model, bios, os.Installed, os.Boot);
    }

    internal static List<T> Query<T>(string scope, string query, Func<ManagementBaseObject, T> map)
    {
        var results = new List<T>();
        using var searcher = new ManagementObjectSearcher(scope, query);
        using var collection = searcher.Get();
        foreach (var item in collection)
        {
            using (item)
            {
                results.Add(map(item));
            }
        }

        return results;
    }

    internal static object? Value(ManagementBaseObject o, string property)
    {
        try
        {
            return o[property];
        }
        catch (ManagementException)
        {
            // Property not present on this Windows build.
            return null;
        }
    }

    internal static string? Str(ManagementBaseObject o, string property)
    {
        var text = Value(o, property)?.ToString()?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    internal static int? Int(ManagementBaseObject o, string property)
    {
        try
        {
            return Value(o, property) is { } v ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : null;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            return null;
        }
    }

    internal static ulong? U64(ManagementBaseObject o, string property)
    {
        try
        {
            return Value(o, property) is { } v ? Convert.ToUInt64(v, CultureInfo.InvariantCulture) : null;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidCastException)
        {
            return null;
        }
    }

    internal static DateTimeOffset? CimDate(ManagementBaseObject o, string property)
    {
        var text = Str(o, property);
        if (text is null)
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(text));
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static int? Positive(int? value) => value is > 0 ? value : null;

    /// <summary>Firmware often reports placeholders such as "To Be Filled By O.E.M." or "Unknown"; treat those as not reported.</summary>
    internal static string? Meaningful(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string[] placeholders = ["To Be Filled By O.E.M.", "Default string", "System manufacturer", "System Product Name", "Unknown", "Undefined", "Not Specified", "0000"];
        return placeholders.Any(p => value.Equals(p, StringComparison.OrdinalIgnoreCase)) ? null : value;
    }
}
