using System.Globalization;
using avgstef.Core.Gaming;
using avgstef.Core.Optimization;
using avgstef.Core.Performance;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;

namespace avgstef.App.Services;

/// <summary>
/// Remembers how every session ran: frame rates while the game is in front, the graphics driver, the profile and the screen.
/// When a session is clearly different from the ones before, the report says so in a sentence.
/// </summary>
public sealed class SessionMemory : IDisposable
{
    internal const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private readonly GameBoostService _boost;
    private readonly FrameService _frames;
    private readonly PerformanceService _performance;
    private readonly GamingConfigStore _config;
    private readonly GameSessionStore _sessions;
    private readonly IDisplayService _displays;
    private readonly IRegistryAccess _registry;
    private readonly ISystemInfoProvider _system;
    private IDisposable? _use;
    private SessionFrames? _history;
    private bool _inFront;
    private DateTimeOffset? _since;
    private string? _note;

    public SessionMemory(
        GameBoostService boost,
        FrameService frames,
        PerformanceService performance,
        GamingConfigStore config,
        GameSessionStore sessions,
        IDisplayService displays,
        IRegistryAccess registry,
        ISystemInfoProvider system)
    {
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _displays = displays ?? throw new ArgumentNullException(nameof(displays));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _system = system ?? throw new ArgumentNullException(nameof(system));
    }

    public void Start()
    {
        _boost.StateChanged += (_, _) => Follow();
        _boost.Reporting += (_, report) => Complete(report);
        _frames.Read += (_, records) => Take(records, _frames.Target);
    }

    public void Dispose() => Stop();

    internal void Take(IReadOnlyList<FrameRecord> records, int inFront)
    {
        if (_history is null)
        {
            return;
        }

        if (_boost.ActiveProcesses.Contains(inFront))
        {
            _inFront = true;
            _history.Add(records, inFront);
        }
        else if (_inFront)
        {
            _inFront = false;
            _history.Break();
        }
    }

    internal void Follow()
    {
        var config = _config.Current;
        var wanted = _boost.IsGameRunning && config.RecordSessions && config.RecordFrames;
        if (wanted && _since != _boost.ActiveSince)
        {
            Stop();
            _since = _boost.ActiveSince;
            _history = new SessionFrames();
            _use = _frames.Use();
            _note = _frames.Problem;
        }
        else if (!wanted && !_boost.IsReporting)
        {
            // Switched off in the middle of a game, or the game was too short for a report.
            Reset();
        }
    }

    internal void Complete(GameSessionReport report)
    {
        _history?.Break();
        if (_history?.Summary() is { } frames)
        {
            report.FpsAverage = Math.Round(frames.Average, 1);
            report.FpsLow1 = Math.Round(frames.Low1, 1);
            report.StuttersPerMinute = Math.Round(frames.StuttersPerMinute, 2);
            report.MeasuredSeconds = Math.Round(frames.Seconds);
        }
        else
        {
            report.FpsNote = _config.Current.RecordFrames ? _note ?? _frames.Problem ?? "The game showed too few pictures to count, or it was never in front." : null;
        }

        Reset();
        report.Profile = _performance.Profile.Name;
        report.DriverVersion = Driver(_registry);
        report.WindowsBuild = _system.GetOperatingSystem().BuildLabel;
        if (_displays.List() is { Count: > 0 } screens)
        {
            var screen = screens.FirstOrDefault(d => d.IsPrimary) ?? screens[0];
            report.Screen = string.Create(CultureInfo.CurrentCulture, $"{screen.Width} × {screen.Height} at {screen.CurrentRefreshRate} Hz");
        }

        report.Comparison = SessionComparison.Explain(report, _sessions.All);
    }

    /// <summary>The driver of the card with the most memory, read fresh each time because it can be updated while avgstef runs.</summary>
    internal static string? Driver(IRegistryAccess registry)
    {
        (string? Version, long Memory) best = (null, -1);
        for (var i = 0; i < 10; i++)
        {
            var key = $@"{DisplayClass}\{i:0000}";
            string? Text(string name) => registry.Read(RegistryHive.LocalMachine, key, name).Value as string;
            if (Text("DriverVersion") is not { } version)
            {
                continue;
            }

            var memory = registry.Read(RegistryHive.LocalMachine, key, "HardwareInformation.qwMemorySize").Value is IConvertible size ? Convert.ToInt64(size, CultureInfo.InvariantCulture) : 0;
            if (memory > best.Memory)
            {
                best = (DriverNames.Friendly(Text("DriverDesc"), version), memory);
            }
        }

        return best.Version;
    }

    private void Reset()
    {
        Stop();
        _history = null;
        _note = null;
        _since = null;
    }

    private void Stop()
    {
        _use?.Dispose();
        _use = null;
        _inFront = false;
    }
}
