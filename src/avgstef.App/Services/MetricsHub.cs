using avgstef.Core.Gaming;
using avgstef.Core.Monitoring;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>One set of live figures. A null means Windows did not report it, and the screen says so.</summary>
public sealed record MetricsSnapshot(
    double? Cpu,
    double? Gpu,
    double? GpuTemperature,
    double? MemoryPercent,
    double? MemoryUsedGb,
    double? MemoryTotalGb,
    double? Ping,
    string? Game,
    TimeSpan? Session,
    double? Frames = null,
    double? Lows = null)
{
    public static MetricsSnapshot Empty { get; } = new(null, null, null, null, null, null, null, null, null);
}

/// <summary>
/// Feeds the Play page, the overlay and the widgets with the same readings, so nothing is measured twice. Costly
/// readings (graphics load, temperature, ping) are only taken while something on screen shows them.
/// </summary>
public sealed class MetricsHub : IDisposable
{
    private const string PingHost = "1.1.1.1";
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(5);

    private readonly LiveMonitorService _monitor;
    private readonly GameBoostService _boost;
    private readonly INetworkProbe _probe;
    private readonly IGpuTemperatureSource? _temperature;
    private readonly TimeProvider _time;
    private readonly FrameService? _frames;
    private readonly ILogger<MetricsHub> _logger;
    private int _users;
    private int _backgroundUsers;
    private int _pingUsers;
    private bool _windowInUse = true;
    private bool _pinging;
    private DateTimeOffset _lastPing;
    private double? _ping;
    private double? _gpuTemperature;

    private bool _failed;

    public MetricsHub(LiveMonitorService monitor, GameBoostService boost, INetworkProbe probe, TimeProvider time, ILogger<MetricsHub> logger, IGpuTemperatureSource? temperature = null, FrameService? frames = null)
    {
        _frames = frames;
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _temperature = temperature;
        _monitor.SampleTaken += OnSample;
    }

    /// <summary>Raised on the UI thread after every reading.</summary>
    public event EventHandler? Updated;

    public MetricsSnapshot Latest { get; private set; } = MetricsSnapshot.Empty;

    /// <summary>False while the main window is minimized or closed to the notification area.</summary>
    public bool WindowInUse
    {
        get => _windowInUse;
        set
        {
            _windowInUse = value;
            Sync();
        }
    }

    /// <summary>Asks for readings until the result is disposed.</summary>
    /// <param name="inBackground">Keep measuring while the main window is not in use (overlay and widgets).</param>
    /// <param name="ping">Also measure the internet delay, with one small ping every few seconds.</param>
    public IDisposable Use(bool inBackground, bool ping)
    {
        _users++;
        _backgroundUsers += inBackground ? 1 : 0;
        _pingUsers += ping ? 1 : 0;
        Sync();
        return new Subscription(() =>
        {
            _users--;
            _backgroundUsers -= inBackground ? 1 : 0;
            _pingUsers -= ping ? 1 : 0;
            Sync();
        });
    }

    public void Dispose() => _monitor.SampleTaken -= OnSample;

    private void Sync()
    {
        _monitor.KeepGpu = _users > 0 && (_windowInUse || _backgroundUsers > 0);
        _monitor.KeepRunning = _backgroundUsers > 0;
        if (_windowInUse || _backgroundUsers > 0)
        {
            _monitor.Resume();
        }
        else
        {
            _monitor.Pause();
        }
    }

    private async void OnSample(object? sender, PerformanceSample sample)
    {
        try
        {
            await TakeAsync(sample);
            _failed = false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Nobody waits for this, so an error here would count as an error of the whole app, once a second.
            if (!_failed)
            {
                _logger.LogError(ex, "The readings for the overlay and the widgets failed");
            }

            _failed = true;
        }
    }

    private async Task TakeAsync(PerformanceSample sample)
    {
        if (_users == 0)
        {
            return;
        }

        if (_temperature is not null)
        {
            _gpuTemperature = await Task.Run(_temperature.Sample);
        }

        if (_pingUsers == 0)
        {
            _ping = null;
        }
        else if (!_pinging && _time.GetUtcNow() - _lastPing >= PingInterval)
        {
            _ = PingAsync();
        }

        const double gigabyte = 1024d * 1024 * 1024;
        Latest = new MetricsSnapshot(
            sample.CpuUsagePercent,
            _monitor.LatestGpu,
            _gpuTemperature,
            sample.Memory?.UsagePercent,
            sample.Memory?.UsedBytes / gigabyte,
            sample.Memory?.TotalBytes / gigabyte,
            _ping,
            _boost.ActiveGame?.Name,
            _boost.ActiveSince is { } since ? _time.GetLocalNow() - since : null,
            _frames?.Current,
            _frames?.Lows);
        Updated?.Invoke(this, EventArgs.Empty);
    }

    private async Task PingAsync()
    {
        _pinging = true;
        _lastPing = _time.GetUtcNow();
        try
        {
            _ping = (await _probe.PingAsync("Internet", PingHost, 1)).Average;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "Ping for the overlay failed");
            _ping = null;
        }
        finally
        {
            _pinging = false;
        }
    }

    private sealed class Subscription(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}
