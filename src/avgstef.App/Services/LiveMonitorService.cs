using System.Windows.Threading;
using avgstef.Core.Collections;
using avgstef.Core.Monitoring;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Samples live performance data on a timer and keeps short histories for graphs.
/// Sampling runs on a worker thread; <see cref="SampleTaken"/> is raised on the thread that awaited it (the UI thread in the app).
/// </summary>
public sealed class LiveMonitorService : IDisposable
{
    public const int HistoryLength = 60;

    /// <summary>Long history for the Monitor page's range selector: one hour at the default 2-second interval.</summary>
    public const int LongHistoryLength = 1800;

    private readonly IPerformanceSource _source;
    private readonly ILogger<LiveMonitorService> _logger;
    private readonly RollingSeries _cpu = new(HistoryLength);
    private readonly RollingSeries _memory = new(HistoryLength);
    private readonly RollingSeries _received = new(HistoryLength);
    private readonly RollingSeries _sent = new(HistoryLength);
    private readonly RollingSeries _cpuLong = new(LongHistoryLength);
    private readonly RollingSeries _memoryLong = new(LongHistoryLength);
    private readonly RollingSeries _gpuLong = new(LongHistoryLength);
    private readonly IGpuLoadSource? _gpu;
    private DispatcherTimer? _timer;
    private bool _isSampling;
    private bool _lastSampleFailed;

    public LiveMonitorService(IPerformanceSource source, ILogger<LiveMonitorService> logger, IGpuLoadSource? gpu = null)
    {
        _gpu = gpu;
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler<PerformanceSample>? SampleTaken;

    public PerformanceSample? Latest { get; private set; }

    public double[] CpuHistory => _cpu.ToArray();

    public double[] MemoryHistory => _memory.ToArray();

    public double[] ReceivedHistory => _received.ToArray();

    public double[] SentHistory => _sent.ToArray();

    public double[] CpuLongHistory => _cpuLong.ToArray();

    public double[] MemoryLongHistory => _memoryLong.ToArray();

    public double[] GpuLongHistory => _gpuLong.ToArray();

    /// <summary>Graphics load of the last sample, when GPU sampling is on and Windows reports it.</summary>
    public double? LatestGpu { get; private set; }

    /// <summary>
    /// GPU load costs a WMI query per sample, so it is only measured while a page that shows it is open.
    /// </summary>
    public bool GpuSamplingEnabled { get; set; }

    /// <summary>Whether the last GPU sample produced a reading; null before the first GPU sample.</summary>
    public bool? GpuReported { get; private set; }

    public TimeSpan Interval => _timer?.Interval ?? TimeSpan.FromSeconds(2);

    public bool IsRunning => _timer?.IsEnabled == true;

    /// <summary>Starts periodic sampling on the current (UI) thread's dispatcher.</summary>
    public void Start(TimeSpan interval)
    {
        if (_timer is not null)
        {
            UpdateInterval(interval);
            return;
        }

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = interval };
        _timer.Tick += OnTick;
        _timer.Start();
        _ = SampleNowAsync();
    }

    /// <summary>Stops sampling (e.g. while the window is minimized) so avgstef uses no CPU in the background.</summary>
    public void Pause()
    {
        if (!KeepRunning)
        {
            _timer?.Stop();
        }
    }

    /// <summary>Set while the overlay or a widget needs readings, so sampling goes on behind a minimized or closed window.</summary>
    public bool KeepRunning { get; set; }

    /// <summary>Set while the overlay, a widget or the Play page shows graphics load.</summary>
    public bool KeepGpu { get; set; }

    /// <summary>Resumes sampling and takes a reading immediately.</summary>
    public void Resume()
    {
        if (_timer is null || _timer.IsEnabled)
        {
            return;
        }

        _timer.Start();
        _ = SampleNowAsync();
    }

    public void UpdateInterval(TimeSpan interval)
    {
        if (_timer is not null && interval > TimeSpan.Zero)
        {
            _timer.Interval = interval;
        }
    }

    public async Task SampleNowAsync()
    {
        if (_isSampling)
        {
            return;
        }

        _isSampling = true;
        try
        {
            var withGpu = (GpuSamplingEnabled || KeepGpu) && _gpu is not null;
            var (sample, gpu) = await Task.Run(() => (_source.Sample(), withGpu ? _gpu!.Sample() : null));
            _lastSampleFailed = false;
            LatestGpu = gpu;
            if (withGpu)
            {
                GpuReported = gpu is not null;
            }
            if (gpu is { } load)
            {
                _gpuLong.Add(load);
            }

            Record(sample);
        }
        catch (Exception ex)
        {
            // Log the first failure of a streak only, so a broken sensor does not flood the log.
            if (!_lastSampleFailed)
            {
                _logger.LogError(ex, "Live performance sampling failed");
            }

            _lastSampleFailed = true;
        }
        finally
        {
            _isSampling = false;
        }
    }

    public void Dispose()
    {
        if (_timer is not null)
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer = null;
        }
    }

    private async void OnTick(object? sender, EventArgs e) => await SampleNowAsync();

    private void Record(PerformanceSample sample)
    {
        if (sample.CpuUsagePercent is { } cpu)
        {
            _cpu.Add(cpu);
            _cpuLong.Add(cpu);
        }

        if (sample.Memory is { } memory)
        {
            _memory.Add(memory.UsagePercent);
            _memoryLong.Add(memory.UsagePercent);
        }

        if (sample.Network is { } network)
        {
            _received.Add(network.ReceivedBytesPerSecond);
            _sent.Add(network.SentBytesPerSecond);
        }

        Latest = sample;
        SampleTaken?.Invoke(this, sample);
    }
}
