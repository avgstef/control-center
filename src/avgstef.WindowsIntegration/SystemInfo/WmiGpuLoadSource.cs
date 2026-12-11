using System.Management;
using System.Runtime.InteropServices;
using avgstef.Core.Monitoring;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.SystemInfo;

/// <summary>
/// Graphics load from Windows' own "GPU Engine" performance counters (the same numbers Task Manager shows). Per adapter
/// the 3D engines of all processes are added up; the busiest adapter wins. Null when Windows does not provide the counters.
/// </summary>
public sealed class WmiGpuLoadSource : IGpuLoadSource
{
    private readonly ILogger<WmiGpuLoadSource> _logger;
    private bool _unavailable;

    public WmiGpuLoadSource(ILogger<WmiGpuLoadSource> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public double? Sample()
    {
        if (_unavailable)
        {
            return null;
        }

        try
        {
            var perAdapter = new Dictionary<string, double>(StringComparer.Ordinal);
            var rows = WindowsHardwareInventoryProvider.Query(@"root\cimv2",
                "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine",
                o => (Name: WindowsHardwareInventoryProvider.Str(o, "Name") ?? string.Empty, Load: (double)(WindowsHardwareInventoryProvider.U64(o, "UtilizationPercentage") ?? 0)));
            foreach (var (name, load) in rows)
            {
                if (!name.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var luid = AdapterKey(name);
                perAdapter[luid] = perAdapter.GetValueOrDefault(luid) + load;
            }

            return perAdapter.Count == 0 ? 0 : Math.Min(100, perAdapter.Values.Max());
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            _logger.LogInformation(ex, "GPU load counters are not available; graphics load will not be shown");
            _unavailable = true;
            return null;
        }
    }

    /// <summary>Instance names look like "pid_1234_luid_0x00000000_0x0000C6F1_phys_0_eng_0_engtype_3D".</summary>
    internal static string AdapterKey(string instance)
    {
        var start = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        var end = instance.IndexOf("_phys_", StringComparison.OrdinalIgnoreCase);
        return start >= 0 && end > start ? instance[start..end] : instance;
    }
}
