using avgstef.Core.Gaming;
using avgstef.Core.Performance;

namespace avgstef.App.Demo;

/// <summary>A pretend graphics card that gets warm and cools down with its fan. Nothing reaches real hardware.</summary>
internal sealed class DemoGraphicsCard : IGraphicsCard
{
    private readonly object _gate = new();
    private GraphicsTuning _tuning = new();
    private double _temperature = 58;
    private double? _fan;
    private double _shown = 42;
    private int _step;

    public GraphicsLimits? Limits { get; } = new(Film.IsOn ? "NVIDIA GeForce RTX 4070" : "Demo graphics card", true, 30, true, 50, 115, 220, true, -300, 300, -1000, 2000);

    public GraphicsReading Read()
    {
        lock (_gate)
        {
            if (Film.Card is { } filmed)
            {
                return filmed;
            }

            _step++;
            var load = 88 + (9 * Math.Sin(_step / 5.0));
            var watts = 220 * _tuning.Power / 100.0 * load / 100;
            var wanted = _fan ?? Math.Clamp((_temperature - 40) * 1.7, 30, 100);
            _shown += (wanted - _shown) * 0.5;
            _temperature += ((42 + (watts * 0.21) - ((_shown - 40) * 0.2)) - _temperature) * 0.25;
            return new GraphicsReading(Math.Round(_temperature), Math.Round(load), Math.Round(_shown), Math.Round(watts), 1905 + _tuning.Core + Math.Round(12 * Math.Sin(_step / 3.0)), 7000 + _tuning.Memory, 6.4, 8, "Power limit");
        }
    }

    public string? SetFan(double? speed)
    {
        lock (_gate)
        {
            _fan = speed;
            return null;
        }
    }

    public string? Apply(GraphicsTuning tuning)
    {
        lock (_gate)
        {
            _tuning = tuning.Clone();
            return null;
        }
    }

    public string? Reset()
    {
        SetFan(null);
        return Apply(new GraphicsTuning());
    }

    public string? ForceReset() => Reset();
}

internal sealed class DemoMotherboardFans : IMotherboardFans
{
    private readonly Dictionary<string, double?> _speeds = [];

    public bool IsDriverInstalled { get; private set; }

    public double? ProcessorTemperature => IsDriverInstalled ? 61 : null;

    public string? Open() => null;

    public IReadOnlyList<FanReading> Read() => !IsDriverInstalled ? [] :
    [
        Fan("/demo/1", "Processor fan", 1180, 44),
        Fan("/demo/2", "Front fans", 820, 38),
        Fan("/demo/3", "Rear fan", 760, 35),
    ];

    public string? Set(string id, double? speed)
    {
        _speeds[id] = speed;
        return null;
    }

    public string? Reset()
    {
        _speeds.Clear();
        return null;
    }

    public Task<string?> ChangeDriverAsync(bool install, CancellationToken cancellationToken = default)
    {
        IsDriverInstalled = install;
        return Task.FromResult<string?>(null);
    }

    private FanReading Fan(string id, string name, double rpm, double speed)
    {
        var now = _speeds.GetValueOrDefault(id) ?? speed;
        return new FanReading(id, name, Math.Round(rpm * now / speed), Math.Round(now), true);
    }
}

internal sealed class DemoStress : IGraphicsStress
{
    public async Task<StressResult> RunAsync(TimeSpan duration, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        while (Film.IsOn && Film.Stress < 1)
        {
            progress?.Report(Film.Stress);
            await Task.Delay(15, cancellationToken).ConfigureAwait(false);
        }

        for (var i = 1; i <= 20 && !Film.IsOn; i++)
        {
            try
            {
                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new StressResult(false, 0, 0, "Stopped.");
            }

            progress?.Report(i / 20.0);
        }

        return new StressResult(true, 0, 9240, null);
    }
}

internal sealed class DemoProcessorPower : IProcessorPower
{
    private ProcessorTuning _tuning = new(2, 100, 5, 50, 33);

    public ProcessorTuning Read() => _tuning;

    public string? Write(ProcessorTuning tuning)
    {
        _tuning = new ProcessorTuning(tuning.Boost ?? _tuning.Boost, tuning.MaxState ?? _tuning.MaxState, tuning.MinState ?? _tuning.MinState, tuning.ActiveCores ?? _tuning.ActiveCores, tuning.Preference ?? _tuning.Preference);
        return null;
    }
}

internal sealed class DemoDns : IDnsSwitcher
{
    private IReadOnlyList<string> _v4 = [];

    public AdapterDns? Read() => new("Ethernet", _v4, [], false, _v4.Count > 0 ? _v4 : ["192.168.1.1"]);

    public Task<string?> SetAsync(string adapter, IReadOnlyList<string> v4, IReadOnlyList<string>? v6, CancellationToken cancellationToken = default)
    {
        _v4 = v4;
        return Task.FromResult<string?>(null);
    }
}

/// <summary>A pretend game at about 118 frames per second with a hiccup now and then, and a few pretend downloads.</summary>
internal sealed class DemoTrace : ISystemTrace
{
    private const int Game = 990001;

    private static DateTime Clock => Film.IsOn ? Film.Now.UtcDateTime : DateTime.UtcNow;

    private long _next;
    private int _frame;
    private int _second;
    private double _drift;
    private double _heavy;
    private Random _random = new(7);
    private DateTime _scene = DateTime.MinValue;

    public static IReadOnlyDictionary<int, string> Names { get; } = Film.IsOn
        ? new Dictionary<int, string> { [990001] = "Red Eclipse", [990002] = "Game updates", [990003] = "Voice chat", [990004] = "Browser", [990005] = "Music" }
        : new Dictionary<int, string>
    {
        [990001] = "ELDEN RING",
        [990002] = "Steam",
        [990003] = "Discord",
        [990004] = "Google Chrome",
        [990005] = "Spotify",
    };

    public string? StartFrames()
    {
        _next = Clock.Ticks;
        return null;
    }

    public void StopFrames()
    {
    }

    public IReadOnlyList<FrameRecord> ReadFrames()
    {
        var records = new List<FrameRecord>();
        var now = Clock.Ticks;
        while (_next < now)
        {
            records.Add(new FrameRecord(_next, Game, FrameSource.Dxgi));
            _frame++;
            var time = 8.4 + (1.1 * Math.Sin(_frame / 160.0)) + (0.5 * Math.Sin(_frame * 1.7)) + (_frame % 610 == 0 ? 26 : 0);
            _next += (long)((Film.IsOn ? SceneTime() : time) * TimeSpan.TicksPerMillisecond);
        }

        return records;
    }

    /// <summary>Starts the same pretend scene again, with its own small differences.</summary>
    public void Rewind(int seed)
    {
        (_random, _drift, _heavy, _scene) = (new Random(seed), 0, 0, new DateTime(_next));
    }

    /// <summary>Frame times of a scene with quiet and busy places, uneven the way a real game is.</summary>
    private double SceneTime()
    {
        double[] places = [7.1, 7.4, 8.9, 8.2, 7.3, 9.6, 10.4, 9.1, 7.9, 7.2, 7.6, 9.9, 8.6, 7.8, 8.4, 7.5];
        var at = (new DateTime(_next) - _scene).TotalSeconds / 2 % places.Length;
        var here = places[(int)at];
        var next = places[((int)at + 1) % places.Length];
        var place = here + ((next - here) * Math.Pow(at % 1, 3));
        _drift = (_drift * 0.985) + ((_random.NextDouble() - 0.5) * 0.24);
        _heavy = _random.NextDouble() < 0.0035 ? 3 + (_random.NextDouble() * 9) : _heavy * 0.72;
        return place + _drift + _heavy + ((_random.NextDouble() - 0.5) * 1.1);
    }

    public string? StartTraffic() => null;

    public void StopTraffic()
    {
    }

    public IReadOnlyList<TrafficRecord> ReadTraffic()
    {
        _second++;
        long Wave(double size, double speed) => (long)(size * (1.2 + Math.Sin(_second / speed)));
        return
        [
            new(990002, Wave(90_000, 4), Wave(5_600_000, 6)),
            new(990001, Wave(24_000, 3), Wave(61_000, 3)),
            new(990003, Wave(11_000, 2), Wave(14_000, 2)),
            new(990004, Wave(9_000, 5), Wave(210_000, 5)),
            new(990005, Wave(1_500, 7), Wave(48_000, 7)),
        ];
    }
}
