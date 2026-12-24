using System.Diagnostics;
using System.Net.NetworkInformation;
using avgstef.App.Demo;
using avgstef.Core.Gaming;
using avgstef.Core.Optimization;
using avgstef.Core.SystemInfo;
using avgstef.WindowsIntegration.Sound;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>Reads what the check before a match needs. Everything runs side by side, so it is done in a few seconds.</summary>
public sealed class MatchFactsReader(
    IRegistryAccess registry,
    IDisplayService displays,
    ISystemInfoProvider system,
    IPerformanceSource performance,
    INetworkProbe probe,
    TrafficService traffic,
    IMicrophone microphone,
    ILogger<MatchFactsReader> logger)
{
    private const string ServicingKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending";
    private const string UpdateKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired";
    private const int Pings = 12;

    public async Task<MatchFacts> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (DemoMode.IsOn)
        {
            await Task.Delay(1500, cancellationToken);
            return new MatchFacts(false, 9.4 * 1024 * 1024, "Steam", displays.List(), true, 214L << 30, Sample(1), Sample(14), null);
        }

        var received = LoadingAsync(cancellationToken);
        var router = Task.Run(async () => probe.FindGateway() is { } gateway ? await probe.PingAsync("Router", gateway, Pings, cancellationToken) : null, cancellationToken);
        var internet = Task.Run(() => probe.PingAsync("Internet", "1.1.1.1", Pings, cancellationToken), cancellationToken);
        var restart = Try<bool?>(() => registry.FindTopmostMissingKey(RegistryHive.LocalMachine, ServicingKey) is null || registry.FindTopmostMissingKey(RegistryHive.LocalMachine, UpdateKey) is null);
        var screens = Try(displays.List) ?? [];
        var muted = await Task.Run(() => Try(microphone.IsMuted), cancellationToken);
        var windows = System.IO.Path.GetPathRoot(Environment.SystemDirectory);
        var free = Try(() => system.GetFixedDrives().FirstOrDefault(d => string.Equals(d.RootPath, windows, StringComparison.OrdinalIgnoreCase))?.FreeBytes);
        var battery = await Task.Run(() => Try(() => performance.Sample().Battery), cancellationToken);
        var (rate, loader) = await received;
        return new MatchFacts(restart, rate, loader, screens, muted, free, await Ping(router), await Ping(internet), battery?.Presence == BatteryPresence.Present ? battery.IsOnAcPower == false : null);
    }

    /// <summary>What arrives over two seconds. The program behind it is only known with administrator rights.</summary>
    private async Task<(double? Rate, string? Loader)> LoadingAsync(CancellationToken cancellationToken)
    {
        var wasRunning = traffic.IsRunning;
        if (!wasRunning)
        {
            traffic.Start();
        }

        try
        {
            var before = Try<long?>(Received);
            var watch = Stopwatch.StartNew();
            await Task.Delay(TimeSpan.FromSeconds(2.5), cancellationToken);
            var after = Try<long?>(Received);
            return before is { } a && after is { } b ? (Math.Max(0, b - a) / watch.Elapsed.TotalSeconds, traffic.Problem is null ? traffic.Apps.MaxBy(p => p.DownPerSecond)?.Name : null) : (null, null);
        }
        finally
        {
            if (!wasRunning)
            {
                traffic.Stop();
            }
        }
    }

    private static long? Received() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && n.GetIPProperties().GatewayAddresses.Count > 0)
        .Sum(n => n.GetIPStatistics().BytesReceived);

    private async Task<LatencyResult?> Ping(Task<LatencyResult?> task)
    {
        try
        {
            return await task;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            logger.LogDebug(ex, "A ping failed");
            return null;
        }
    }

    private T? Try<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogDebug(ex, "A reading for the match check failed");
            return default;
        }
    }

    private static LatencyResult Sample(double delay) => new("Demo", Enumerable.Range(0, Pings).Select(i => (double?)(delay + (i % 3 * 0.4))).ToList());
}
