using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using avgstef.Core.SystemInfo;
using avgstef.WindowsIntegration.Native;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.SystemInfo;

/// <summary>
/// Live CPU, memory, network and battery readings from Win32 APIs.
/// CPU and network rates need a previous sample, so the first reading reports them as unavailable.
/// </summary>
public sealed class WindowsPerformanceSource : IPerformanceSource
{
    private readonly ILogger<WindowsPerformanceSource> _logger;
    private readonly TimeProvider _time;
    private readonly object _sync = new();
    private CpuTimes? _lastCpu;
    private NetworkCounters? _lastNetwork;
    private string? _lastNetworkSignature;
    private bool _networkWarningLogged;

    public WindowsPerformanceSource(ILogger<WindowsPerformanceSource> logger, TimeProvider time)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public PerformanceSample Sample()
    {
        lock (_sync)
        {
            return new PerformanceSample(
                _time.GetLocalNow(),
                SampleCpu(),
                SampleMemory(),
                SampleNetwork(),
                SampleBattery());
        }
    }

    private double? SampleCpu()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _logger.LogDebug("GetSystemTimes failed with error {Win32Error}", Marshal.GetLastWin32Error());
            return null;
        }

        var current = new CpuTimes(idle.Value, kernel.Value, user.Value);
        var usage = _lastCpu is { } previous ? CpuUsageCalculator.Compute(previous, current) : null;
        _lastCpu = current;
        return usage;
    }

    private MemoryStatus? SampleMemory()
    {
        var status = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (!NativeMethods.GlobalMemoryStatusEx(ref status))
        {
            _logger.LogDebug("GlobalMemoryStatusEx failed with error {Win32Error}", Marshal.GetLastWin32Error());
            return null;
        }

        return new MemoryStatus(status.ullTotalPhys, status.ullAvailPhys);
    }

    private NetworkThroughput? SampleNetwork()
    {
        long received = 0;
        long sent = 0;
        var ids = new List<string>();

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                try
                {
                    var stats = nic.GetIPStatistics();
                    received += stats.BytesReceived;
                    sent += stats.BytesSent;
                    ids.Add(nic.Id);
                }
                catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
                {
                    // Some virtual adapters do not expose statistics; they are skipped.
                }
            }
        }
        catch (NetworkInformationException ex)
        {
            if (!_networkWarningLogged)
            {
                _logger.LogWarning(ex, "Network statistics are unavailable");
                _networkWarningLogged = true;
            }

            _lastNetwork = null;
            return null;
        }

        ids.Sort(StringComparer.Ordinal);
        var signature = string.Join('|', ids);
        var current = new NetworkCounters(received, sent, Stopwatch.GetTimestamp());
        var previous = _lastNetwork;
        var adaptersChanged = !string.Equals(signature, _lastNetworkSignature, StringComparison.Ordinal);

        _lastNetwork = current;
        _lastNetworkSignature = signature;

        // When adapters connect or disconnect, the totals jump; skip one reading instead of reporting a false spike.
        if (previous is null || adaptersChanged)
        {
            return null;
        }

        return NetworkRateCalculator.Compute(previous.Value, current, Stopwatch.Frequency);
    }

    private BatteryStatus SampleBattery()
    {
        if (!NativeMethods.GetSystemPowerStatus(out var status))
        {
            return BatteryStatus.UnknownStatus;
        }

        return BatteryStatusMapper.Map(status.ACLineStatus, status.BatteryFlag, status.BatteryLifePercent);
    }
}

public static class BatteryStatusMapper
{
    private const byte FlagCharging = 8;
    private const byte FlagNoSystemBattery = 128;
    private const byte FlagUnknown = 255;
    private const byte PercentUnknown = 255;

    /// <summary>Maps the raw SYSTEM_POWER_STATUS fields to a <see cref="BatteryStatus"/>.</summary>
    public static BatteryStatus Map(byte acLineStatus, byte batteryFlag, byte batteryLifePercent)
    {
        if (batteryFlag == FlagUnknown)
        {
            return BatteryStatus.UnknownStatus;
        }

        bool? onAc = acLineStatus switch
        {
            0 => false,
            1 => true,
            _ => null,
        };

        if ((batteryFlag & FlagNoSystemBattery) != 0)
        {
            return BatteryStatus.NoBattery with { IsOnAcPower = onAc };
        }

        int? percent = batteryLifePercent is PercentUnknown or > 100 ? null : batteryLifePercent;
        var charging = (batteryFlag & FlagCharging) != 0;
        return new BatteryStatus(BatteryPresence.Present, percent, onAc, charging);
    }
}
