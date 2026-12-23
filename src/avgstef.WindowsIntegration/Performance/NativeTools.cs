using System.ComponentModel;
using System.Runtime.InteropServices;
using avgstef.Core.Performance;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Performance;

/// <summary>Pictures and network traffic per program, from Windows' own event tracing (native/avgstef_native.c).</summary>
public sealed class SystemTrace : ISystemTrace, IDisposable
{
    private const int Frames = 0;
    private const int Network = 1;

    private readonly ILogger<SystemTrace> _logger;
    private readonly FrameItem[] _frames = new FrameItem[16384];
    private readonly TrafficItem[] _traffic = new TrafficItem[1024];
    private readonly bool[] _started = new bool[2];

    public SystemTrace(ILogger<SystemTrace> logger) => _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public string? StartFrames() => Start(Frames);

    public void StopFrames() => Stop(Frames);

    public string? StartTraffic() => Start(Network);

    public void StopTraffic() => Stop(Network);

    public IReadOnlyList<FrameRecord> ReadFrames()
    {
        lock (_frames)
        {
            var result = new List<FrameRecord>();
            int count;
            while ((count = Native.avgstef_trace_frames(_frames, _frames.Length)) > 0)
            {
                for (var i = 0; i < count; i++)
                {
                    result.Add(new FrameRecord(_frames[i].Time, (int)_frames[i].Process, (FrameSource)_frames[i].Source));
                }

                if (count < _frames.Length)
                {
                    break;
                }
            }

            return result;
        }
    }

    public IReadOnlyList<TrafficRecord> ReadTraffic()
    {
        lock (_traffic)
        {
            var count = Native.avgstef_trace_traffic(_traffic, _traffic.Length);
            return _traffic.Take(count).Select(t => new TrafficRecord((int)t.Process, (long)t.Sent, (long)t.Received)).ToList();
        }
    }

    public void Dispose()
    {
        Stop(Frames);
        Stop(Network);
    }

    private string? Start(int which)
    {
        try
        {
            var error = Native.avgstef_trace_start(which);
            if (error == 0)
            {
                _started[which] = true;
                return null;
            }

            _logger.LogWarning("Tracing {Which} did not start: {Error}", which == Frames ? "frames" : "network", error);
            return error == 5 ? "This needs administrator rights." : new Win32Exception(error).Message;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _logger.LogError(ex, "avgstef_native.dll is missing");
            return "A part of avgstef is missing. Install it again.";
        }
    }

    private void Stop(int which)
    {
        // The library keeps one trace for the whole program, so only the one who started it may end it.
        if (!_started[which])
        {
            return;
        }

        _started[which] = false;
        try
        {
            Native.avgstef_trace_stop(which);
        }
        catch (DllNotFoundException)
        {
            // Never started, so there is nothing to stop.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FrameItem
    {
        public long Time;
        public uint Process;
        public uint Source;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TrafficItem
    {
        public uint Process;
        public uint Reserved;
        public ulong Sent;
        public ulong Received;
    }
}

/// <summary>Keeps the graphics card busy, checks every calculation and its memory, and reports mistakes.</summary>
public sealed class GraphicsStress : IGraphicsStress
{
    private const int Megabytes = 512;
    private readonly bool _software;
    private readonly ILogger<GraphicsStress> _logger;

    public GraphicsStress(ILogger<GraphicsStress> logger)
        : this(logger, software: false)
    {
    }

    /// <param name="software">Windows' software renderer, to check the test itself on a PC without a graphics card.</param>
    public GraphicsStress(ILogger<GraphicsStress> logger, bool software)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _software = software;
    }

    public Task<StressResult> RunAsync(TimeSpan duration, IProgress<double>? progress, CancellationToken cancellationToken)
        => Task.Factory.StartNew(() => Run(duration, progress, cancellationToken), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private StressResult Run(TimeSpan duration, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var error = Native.avgstef_gpu_open(0, _software ? 1 : 0, _software ? 16u : Megabytes, out var test);
        if (error != 0)
        {
            return new StressResult(false, 0, 0, $"The test could not start (0x{error:X8}).");
        }

        try
        {
            using var stop = cancellationToken.Register(() => Native.avgstef_gpu_cancel(test));
            const int parts = 20;
            ulong mistakes = 0;
            var scores = new List<double>();
            for (var i = 0; i < parts; i++)
            {
                error = Native.avgstef_gpu_run(test, duration.TotalSeconds / parts, out var wrong, out var score);
                if (error == 1 || cancellationToken.IsCancellationRequested)
                {
                    return new StressResult(false, (long)mistakes, 0, "Stopped.");
                }

                if (error != 0)
                {
                    _logger.LogWarning("The graphics driver stopped during the test: 0x{Error:X8}", error);
                    return new StressResult(false, (long)mistakes, 0, "The graphics driver stopped. The card cannot hold these clocks.");
                }

                mistakes += wrong;
                scores.Add(score);
                if (mistakes > 0)
                {
                    break;
                }

                progress?.Report((i + 1.0) / parts);
            }

            var steady = scores.Skip(scores.Count / 4).Where(s => s > 0).Order().ToList();
            return new StressResult(true, (long)mistakes, steady.Count == 0 ? 0 : steady[steady.Count / 2], mistakes > 0 ? "The card made mistakes at these clocks." : null);
        }
        finally
        {
            Native.avgstef_gpu_close(test);
        }
    }
}

internal static class Native
{
    private const string Library = "avgstef_native.dll";

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int avgstef_trace_start(int which);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void avgstef_trace_stop(int which);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int avgstef_trace_frames([Out] SystemTrace.FrameItem[] target, int capacity);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int avgstef_trace_traffic([Out] SystemTrace.TrafficItem[] target, int capacity);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int avgstef_gpu_open(uint vendor, int software, uint megabytes, out IntPtr test);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int avgstef_gpu_run(IntPtr test, double seconds, out ulong wrong, out double score);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void avgstef_gpu_cancel(IntPtr test);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void avgstef_gpu_close(IntPtr test);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int avgstef_present_selftest(int count, int milliseconds);
}
