using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using avgstef.App.Demo;
using avgstef.Core.Performance;
using avgstef.Modules.Gaming;

namespace avgstef.App.Services;

/// <summary>
/// Counts the pictures of the program in front, from what Windows itself reports. It only runs while something shows or
/// records frame rates.
/// </summary>
public sealed class FrameService : IDisposable
{
    /// <summary>Windows' own surfaces and avgstef are never "the game".</summary>
    private static readonly HashSet<string> NotGames = new(["dwm", "explorer", "avgstef", "applicationframehost", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "lockapp", "idle", "system"], StringComparer.OrdinalIgnoreCase);

    private readonly ISystemTrace _trace;
    private readonly FrameCounter _counter = new();
    private readonly DispatcherTimer _timer;
    private int _users;
    private bool _running;
    private bool _reading;

    public FrameService(ISystemTrace trace)
    {
        _trace = trace ?? throw new ArgumentNullException(nameof(trace));
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += async (_, _) => await ReadAsync();
    }

    /// <summary>Raised on the UI thread with everything Windows reported since the last time.</summary>
    public event EventHandler<IReadOnlyList<FrameRecord>>? Read;

    public double? Current { get; private set; }

    /// <summary>The slowest 1% of the last ten seconds.</summary>
    public double? Lows { get; private set; }

    /// <summary>The program that is measured, or 0.</summary>
    public int Target { get; private set; }

    public string? TargetName { get; private set; }

    /// <summary>Why nothing can be measured, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Counts until the result is disposed.</summary>
    public IDisposable Use()
    {
        if (_users++ == 0)
        {
            Problem = _trace.StartFrames();
            _running = Problem is null;
            _timer.IsEnabled = _running;
        }

        return new Subscription(this);
    }

    public void Dispose() => Stop();

    /// <summary>Reads at once, for recordings.</summary>
    internal Task PumpAsync() => ReadAsync();

    private void Stop()
    {
        _timer.Stop();
        if (_running)
        {
            _running = false;
            _trace.StopFrames();
        }

        _counter.Clear();
        (Current, Lows, Target, TargetName) = (null, null, 0, null);
    }

    private async Task ReadAsync()
    {
        if (_reading)
        {
            return;
        }

        _reading = true;
        try
        {
            var records = await Task.Run(_trace.ReadFrames);
            if (!_running)
            {
                return;
            }

            _counter.Add(records);
            Aim();
            Read?.Invoke(this, records);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Nobody waits for a timer, and the next second would fail in the same way.
            Stop();
            Problem = "Counting frames stopped: " + Core.Results.PlainError.Explain(ex);
        }
        finally
        {
            _reading = false;
        }
    }

    private void Aim()
    {
        var (id, name) = DemoMode.IsOn ? (_counter.Processes.FirstOrDefault(), Film.IsOn ? "Red Eclipse" : "ELDEN RING") : InFront();
        if (id != 0 && _counter.FramesPerSecond(id) is { } now)
        {
            (Target, TargetName, Current, Lows) = (id, name, now, _counter.Low1(id));
        }
        else
        {
            (Target, TargetName, Current, Lows) = (0, null, null, null);
        }
    }

    private static (int Id, string? Name) InFront()
    {
        if (GetWindowThreadProcessId(GetForegroundWindow(), out var id) == 0 || id == 0)
        {
            return (0, null);
        }

        try
        {
            using var process = Process.GetProcessById((int)id);
            var name = process.ProcessName;
            return NotGames.Contains(name) ? (0, null) : ((int)id, string.IsNullOrWhiteSpace(process.MainWindowTitle) ? name : process.MainWindowTitle);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (0, null);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    private sealed class Subscription(FrameService owner) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (!_done)
            {
                _done = true;
                if (--owner._users == 0)
                {
                    owner.Stop();
                }
            }
        }
    }
}

public enum FrameTestPhase
{
    Idle,
    Waiting,
    Recording,
}

/// <summary>Records one measurement of a game: waits until a game shows pictures, then measures for the chosen time.</summary>
public sealed class FrameTestService : IDisposable
{
    private readonly FrameService _frames;
    private readonly FrameRunStore _store;
    private readonly GameBoostService _boost;
    private readonly PerformanceService _performance;
    private readonly MetricsHub _hub;
    private readonly Core.Gaming.IDisplayService _displays;
    private readonly TimeProvider _time;
    private readonly List<double> _load = [];
    private readonly List<double> _temperature = [];
    private IDisposable? _use;
    private IDisposable? _readings;
    private FrameCounter? _record;
    private int _process;
    private string _game = string.Empty;
    private DateTimeOffset _started;
    private DateTimeOffset _waitingSince;

    public FrameTestService(FrameService frames, FrameRunStore store, GameBoostService boost, PerformanceService performance, MetricsHub hub, Core.Gaming.IDisplayService displays, TimeProvider time)
    {
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _displays = displays ?? throw new ArgumentNullException(nameof(displays));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public event EventHandler? Changed;

    public FrameTestPhase Phase { get; private set; }

    public int Seconds { get; set; } = 60;

    public string? Problem { get; private set; }

    public string Game => _game;

    public double Progress => Phase == FrameTestPhase.Recording ? Math.Clamp((_time.GetUtcNow() - _started).TotalSeconds / Seconds, 0, 1) : 0;

    /// <summary>The last finished measurement.</summary>
    public FrameRun? Last { get; private set; }

    /// <summary>Starts, or stops early and keeps what was measured.</summary>
    public void Toggle()
    {
        if (Phase == FrameTestPhase.Idle)
        {
            Start();
        }
        else
        {
            Finish();
        }
    }

    public void Start()
    {
        if (Phase != FrameTestPhase.Idle)
        {
            return;
        }

        _use = _frames.Use();
        Problem = _frames.Problem;
        if (Problem is not null)
        {
            End();
            return;
        }

        _readings = _hub.Use(inBackground: true, ping: false);
        _frames.Read += OnRead;
        _waitingSince = _time.GetUtcNow();
        Set(FrameTestPhase.Waiting);
    }

    public void Cancel()
    {
        Problem = null;
        End();
    }

    public void Dispose() => End();

    private void OnRead(object? sender, IReadOnlyList<FrameRecord> records)
    {
        var now = _time.GetUtcNow();
        if (Phase == FrameTestPhase.Waiting)
        {
            if (_frames.Target != 0)
            {
                _process = _frames.Target;
                _game = _boost.ActiveGame?.Name ?? _frames.TargetName ?? "Game";
                _record = new FrameCounter(1200);
                _load.Clear();
                _temperature.Clear();
                _started = now;
                System.Media.SystemSounds.Asterisk.Play();
                Set(FrameTestPhase.Recording);
            }
            else if (now - _waitingSince > TimeSpan.FromMinutes(5))
            {
                Problem = "No game showed up within five minutes.";
                End();
            }

            return;
        }

        if (Phase != FrameTestPhase.Recording)
        {
            return;
        }

        _record!.Add(records.Where(r => r.Process == _process).ToList());
        Note(_load, _hub.Latest.Gpu);
        Note(_temperature, _hub.Latest.GpuTemperature);
        if ((now - _started).TotalSeconds >= Seconds)
        {
            Finish();
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static void Note(List<double> list, double? value)
    {
        if (value is { } number)
        {
            list.Add(number);
        }
    }

    private void Finish()
    {
        if (Phase == FrameTestPhase.Recording && _record is not null)
        {
            var times = _record.FrameTimes(_process, 1200);
            if (FrameStatistics.From(times) is { Seconds: >= 5 } stats)
            {
                var rate = _displays.List().FirstOrDefault(d => d.IsPrimary)?.CurrentRefreshRate;
                Last = new FrameRun
                {
                    Game = _game,
                    Taken = _time.GetLocalNow(),
                    Seconds = Math.Round(stats.Seconds, 1),
                    Average = Math.Round(stats.Average, 1),
                    Low1 = Math.Round(stats.Low1, 1),
                    Low01 = Math.Round(stats.Low01, 1),
                    Stutters = stats.Stutters,
                    Graph = [.. FrameStatistics.Graph(times, 120)],
                    Setup = _performance.Profile.Name + (rate is null ? string.Empty : $", {rate} Hz"),
                    GraphicsLoad = _load.Count == 0 ? null : Math.Round(_load.Average()),
                    GraphicsTemperature = _temperature.Count == 0 ? null : Math.Round(_temperature.Max()),
                };
                _store.Update(s => s.Runs.Insert(0, Last));
                Problem = null;
                System.Media.SystemSounds.Asterisk.Play();
            }
            else
            {
                Problem = "The game showed too few pictures for a result. Measure at least five seconds of play.";
            }
        }

        End();
    }

    private void End()
    {
        _frames.Read -= OnRead;
        _use?.Dispose();
        _use = null;
        _readings?.Dispose();
        _readings = null;
        _record = null;
        Set(FrameTestPhase.Idle);
    }

    private void Set(FrameTestPhase phase)
    {
        Phase = phase;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Which programs use the internet connection, once a second. The Network page and the match check can need it at the same
/// time, so each says who it is, and it ends only when nobody needs it any more.
/// </summary>
public sealed class TrafficService : IDisposable
{
    private readonly HashSet<object> _users = new(ReferenceEqualityComparer.Instance);
    private readonly ISystemTrace _trace;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<int, (string Name, int Quiet)> _names = [];
    private readonly Dictionary<string, AppTotals> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stopwatch _clock = new();
    private bool _running;
    private bool _reading;

    public TrafficService(ISystemTrace trace)
    {
        _trace = trace ?? throw new ArgumentNullException(nameof(trace));
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) => await ReadAsync();
    }

    public event EventHandler? Updated;

    public string? Problem { get; private set; }

    public bool IsRunning => _running;

    /// <summary>The busiest programs first.</summary>
    public IReadOnlyList<Core.Gaming.AppTraffic> Apps { get; private set; } = [];

    public double Down { get; private set; }

    public double Up { get; private set; }

    public void Start(object user)
    {
        _users.Add(user);
        if (_running)
        {
            return;
        }

        Problem = _trace.StartTraffic();
        _running = Problem is null;
        if (_running)
        {
            _apps.Clear();
            _clock.Restart();
            _timer.Start();
        }

        Updated?.Invoke(this, EventArgs.Empty);
    }

    public void Stop(object user)
    {
        _users.Remove(user);
        if (_users.Count == 0)
        {
            End();
        }
    }

    public void Dispose()
    {
        _users.Clear();
        End();
    }

    private void End()
    {
        _timer.Stop();
        if (_running)
        {
            _running = false;
            _trace.StopTraffic();
        }
    }

    private async Task ReadAsync()
    {
        if (_reading)
        {
            return;
        }

        _reading = true;
        try
        {
            var records = await Task.Run(() =>
            {
                var traffic = _trace.ReadTraffic();
                ForgetNames(traffic.Select(r => r.Process).ToHashSet());
                return traffic.Select(r => (Name: NameOf(r.Process), r.Sent, r.Received)).ToList();
            });
            var seconds = Math.Max(0.2, _clock.Elapsed.TotalSeconds);
            _clock.Restart();
            foreach (var app in _apps.Values)
            {
                app.Down = app.Up = 0;
            }

            foreach (var (name, sent, received) in records)
            {
                if (!_apps.TryGetValue(name, out var app))
                {
                    _apps[name] = app = new AppTotals();
                }

                app.Down += received / seconds;
                app.Up += sent / seconds;
                app.Total += sent + received;
            }

            // A smoothed order, so the list does not jump every second.
            foreach (var app in _apps.Values)
            {
                app.Recent = (app.Recent * 0.7) + ((app.Down + app.Up) * 0.3);
            }

            Down = _apps.Values.Sum(a => a.Down);
            Up = _apps.Values.Sum(a => a.Up);
            Apps = _apps.OrderByDescending(a => a.Value.Recent).ThenByDescending(a => a.Value.Total).Take(12)
                .Select(a => new Core.Gaming.AppTraffic(a.Key, a.Value.Down, a.Value.Up, a.Value.Total)).ToList();
            Updated?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            End();
            Problem = "Measuring the connection stopped: " + Core.Results.PlainError.Explain(ex);
            Updated?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _reading = false;
        }
    }

    /// <summary>Windows gives the number of an ended program to a new one, so a name is only kept while its program is busy.</summary>
    private void ForgetNames(HashSet<int> busy)
    {
        lock (_names)
        {
            foreach (var id in _names.Keys.ToList())
            {
                _names[id] = busy.Contains(id) ? _names[id] with { Quiet = 0 } : _names[id] with { Quiet = _names[id].Quiet + 1 };
                if (_names[id].Quiet > 10)
                {
                    _names.Remove(id);
                }
            }
        }
    }

    private string NameOf(int id)
    {
        if (id is 0 or 4)
        {
            return "Windows";
        }

        lock (_names)
        {
            if (_names.TryGetValue(id, out var known))
            {
                return known.Name;
            }

            var name = "Ended program";
            try
            {
                using var process = Process.GetProcessById(id);
                name = process.ProcessName;
                try
                {
                    if (process.MainModule?.FileVersionInfo.FileDescription is { Length: > 1 and < 60 } description)
                    {
                        name = description.Trim();
                    }
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Protected programs keep their short name.
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // It ended between the packet and now.
            }

            name = DemoMode.IsOn && Demo.DemoTrace.Names.TryGetValue(id, out var sample) ? sample : name;
            _names[id] = (name, 0);
            return name;
        }
    }

    private sealed class AppTotals
    {
        public double Down { get; set; }

        public double Up { get; set; }

        public double Recent { get; set; }

        public long Total { get; set; }
    }
}
