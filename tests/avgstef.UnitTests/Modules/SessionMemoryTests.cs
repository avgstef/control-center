using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Core.Optimization;
using avgstef.Core.Performance;
using avgstef.Modules.Gaming;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

public class SessionFramesTests
{
    private const int Game = 42;

    /// <summary>Pictures with the given times between them, in blocks like Windows reports them.</summary>
    private static List<List<FrameRecord>> Records(IEnumerable<double> milliseconds, FrameSource source = FrameSource.Dxgi, int process = Game, int block = 60)
    {
        long time = 5_000_000_000;
        var all = new List<FrameRecord> { new(time, process, source) };
        foreach (var ms in milliseconds)
        {
            time += (long)(ms * TimeSpan.TicksPerMillisecond);
            all.Add(new FrameRecord(time, process, source));
        }

        return all.Chunk(block).Select(c => c.ToList()).ToList();
    }

    private static SessionFrameSummary Run(IEnumerable<double> milliseconds)
    {
        var frames = new SessionFrames();
        foreach (var part in Records(milliseconds))
        {
            frames.Add(part, Game);
        }

        frames.Break();
        return frames.Summary()!;
    }

    [Fact]
    public void The_table_gives_the_same_figures_as_the_full_list()
    {
        var random = new Random(7);
        var times = Enumerable.Range(0, 40_000).Select(i => i % 997 == 500 ? 70.0 : 6 + (random.NextDouble() * 6)).ToList();

        var exact = FrameStatistics.From(times)!;
        var table = Run(times);

        Assert.Equal(exact.Frames, table.Frames);
        Assert.InRange(table.Average, exact.Average * 0.999, exact.Average * 1.001);
        Assert.InRange(table.Low1, exact.Low1 * 0.995, exact.Low1 * 1.005);
        Assert.Equal(exact.Stutters, table.Stutters);
        Assert.True(table.Stutters >= 40);
    }

    [Fact]
    public void Loading_screens_do_not_count()
    {
        var steady = Run(Enumerable.Repeat(10.0, 2000));
        var withPause = Run(Enumerable.Repeat(10.0, 1000).Append(9000).Concat(Enumerable.Repeat(10.0, 999)));

        Assert.InRange(steady.Average, 99.5, 100.5);
        Assert.InRange(withPause.Average, 99.5, 100.5);
        Assert.Equal(0, withPause.Stutters);
        Assert.InRange(withPause.Seconds, 19.9, 20.1);
    }

    [Fact]
    public void Time_in_another_window_does_not_count()
    {
        var frames = new SessionFrames();
        foreach (var part in Records(Enumerable.Repeat(10.0, 1000)))
        {
            frames.Add(part, Game);
        }

        frames.Break();

        // The game comes back a second later; the gap itself is no picture.
        long time = 5_000_000_000 + (11_000 * TimeSpan.TicksPerMillisecond);
        frames.Add(Enumerable.Range(0, 1001).Select(i => new FrameRecord(time + (i * 10 * TimeSpan.TicksPerMillisecond), Game, FrameSource.Dxgi)).ToList(), Game);
        frames.Break();

        Assert.InRange(frames.Summary()!.Seconds, 19.9, 20.1);
    }

    [Fact]
    public void Order_between_the_parts_of_Windows_does_not_matter_and_the_real_source_counts()
    {
        var frames = new SessionFrames();
        var dxgi = Records(Enumerable.Repeat(10.0, 3000)).SelectMany(r => r).ToList();
        var kernel = Records(Enumerable.Repeat(5.0, 6000), FrameSource.Kernel).SelectMany(r => r).ToList();
        var few = Records(Enumerable.Repeat(100.0, 20), FrameSource.Direct3D9).SelectMany(r => r).ToList();
        foreach (var part in dxgi.Concat(kernel).Concat(few).OrderBy(r => r.Time).Chunk(90))
        {
            frames.Add(part.Reverse().ToList(), Game);
        }

        frames.Break();
        Assert.InRange(frames.Summary()!.Average, 99, 101);
    }

    [Fact]
    public void A_few_pictures_are_no_result() => Assert.Null(new SessionFrames().Summary());

    [Fact]
    public void Ten_minutes_at_240_pictures_a_second_are_added_up_in_a_moment()
    {
        var frames = new SessionFrames();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var part in Records(Enumerable.Repeat(1000 / 240.0, 240 * 60 * 10), block: 120))
        {
            frames.Add(part, Game);
        }

        Assert.InRange(watch.ElapsedMilliseconds, 0, 3000);
        Assert.InRange(frames.Summary()!.Average, 239, 241);
    }
}

public class SessionComparisonTests
{
    private static GameSessionReport Session(int daysAgo, double fps, double? low = null, string driver = "581.80", string game = "steam:1", double minutes = 60) => new()
    {
        GameId = game,
        GameName = "Game",
        Started = new DateTimeOffset(2026, 12, 24, 20, 0, 0, TimeSpan.Zero).AddDays(-daysAgo),
        Ended = new DateTimeOffset(2026, 12, 24, 20, 0, 0, TimeSpan.Zero).AddDays(-daysAgo).AddMinutes(minutes),
        FpsAverage = fps,
        FpsLow1 = low ?? fps * 0.75,
        MeasuredSeconds = minutes * 60,
        DriverVersion = driver,
        Profile = "Standard",
        Screen = "2560 × 1440 at 144 Hz",
    };

    [Fact]
    public void A_clear_drop_is_said_with_what_is_different()
    {
        var text = SessionComparison.Explain(Session(0, 96, driver: "591.44"), [Session(1, 112), Session(3, 111), Session(5, 113)]);

        Assert.StartsWith("14% fewer frames than in the last 3 sessions: 96 instead of 112 per second.", text, StringComparison.Ordinal);
        Assert.Contains("graphics driver 591.44 instead of 581.80", text, StringComparison.Ordinal);
        Assert.DoesNotContain("because", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_known_difference_it_says_so()
        => Assert.Contains("Nothing avgstef keeps an eye on is different", SessionComparison.Explain(Session(0, 80), [Session(1, 112), Session(3, 111)]), StringComparison.Ordinal);

    [Fact]
    public void Only_slower_moments_are_a_message_of_their_own()
        => Assert.Contains("slowest moments are", SessionComparison.Explain(Session(0, 112, 50), [Session(1, 112, 84), Session(3, 111, 85)]), StringComparison.Ordinal);

    [Theory]
    [InlineData(109)]
    [InlineData(115)]
    public void Small_differences_stay_unsaid(double fps) => Assert.Null(SessionComparison.Explain(Session(0, fps), [Session(1, 112), Session(3, 111)]));

    [Fact]
    public void Sessions_that_always_vary_stay_unsaid()
        => Assert.Null(SessionComparison.Explain(Session(0, 95), [Session(1, 130), Session(3, 100), Session(5, 121)]));

    [Fact]
    public void One_earlier_session_other_games_and_short_ones_are_not_enough()
    {
        Assert.Null(SessionComparison.Explain(Session(0, 60), [Session(1, 112)]));
        Assert.Null(SessionComparison.Explain(Session(0, 60), [Session(1, 112), Session(2, 112, game: "steam:2")]));
        Assert.Null(SessionComparison.Explain(Session(0, 60), [Session(1, 112), Session(2, 112, minutes: 2)]));
        Assert.Null(SessionComparison.Explain(Session(0, 60, minutes: 2), [Session(1, 112), Session(2, 112)]));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", "32.0.15.9144", "591.44")]
    [InlineData("NVIDIA GeForce RTX 4070", "31.0.15.3623", "536.23")]
    [InlineData("AMD Radeon RX 7800 XT", "32.0.12033.1030", "32.0.12033.1030")]
    [InlineData("NVIDIA GeForce RTX 4070", "", null)]
    public void Driver_versions_are_shown_the_way_people_know_them(string card, string version, string? expected)
        => Assert.Equal(expected, DriverNames.Friendly(card, version));
}

/// <summary>From a running game to the sentence in its report.</summary>
public sealed class SessionMemoryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "avgstef-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeRunningProcesses _processes = new();
    private readonly FakeRegistry _registry = new();
    private readonly GamingConfigStore _config;
    private readonly GameSessionStore _sessions;
    private readonly GameBoostService _boost;
    private readonly PerformanceService _performance;
    private readonly FakeTrace _trace = new();
    private readonly SessionMemory _memory;

    public SessionMemoryTests()
    {
        var paths = new FakeAppPaths(_folder);
        Directory.CreateDirectory(paths.ConfigurationDirectory);
        Directory.CreateDirectory(paths.ApplicationDataDirectory);
        _config = new GamingConfigStore(paths, NullLogger<GamingConfigStore>.Instance);
        _sessions = new GameSessionStore(paths, NullLogger<GameSessionStore>.Instance);
        var game = new GameInfo("custom:1", "Test game", GameLauncher.Custom, string.Empty, "/games/test.exe", null, null, null);
        var source = new FakePerformanceSource();
        var system = new FakeSystemInfoProvider();
        _boost = new GameBoostService(new FakeLibraryScanner([game]), _processes, new FakePowerPlans(), _registry, system, source,
            new LiveMonitorService(source, NullLogger<LiveMonitorService>.Instance), _config, _sessions, new BoostStateStore(paths, NullLogger<BoostStateStore>.Instance),
            new RecordingNotificationService(), new RecordingActivityLog(), TimeProvider.System, NullLogger<GameBoostService>.Instance);
        _boost.SetLibraryForTests([game]);
        _performance = new PerformanceService(new DemoGraphicsCard(), new DemoMotherboardFans(), new DemoPowerMode(), new DemoStress(),
            new PerformanceConfigStore(paths, NullLogger<PerformanceConfigStore>.Instance), _boost, new RecordingNotificationService(), new ImmediateDispatcher(), paths, NullLogger<PerformanceService>.Instance);
        _memory = new SessionMemory(_boost, new FrameService(_trace), _performance, _config, _sessions, new DemoDisplayService(), _registry, system);
        _memory.Start();
    }

    public void Dispose()
    {
        _performance.Dispose();
        _boost.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A temporary folder; Windows clears it.
        }
    }

    private static IReadOnlyList<FrameRecord> Frames(int process, int count, double ms, int from = 0)
        => Enumerable.Range(0, count + 1).Select(i => new FrameRecord(5_000_000_000 + (long)((from + i) * ms * TimeSpan.TicksPerMillisecond), process, FrameSource.Dxgi)).ToList();

    private async Task PlayAsync(Action whileRunning)
    {
        _processes.Processes.Add(new RunningProcess(42, "test", "/games/test.exe"));
        await _boost.TickAsync();
        await _boost.TickAsync();
        whileRunning();
        _processes.Processes.Clear();
        await _boost.TickAsync();
        await _boost.TickAsync();
    }

    [Fact]
    public async Task Frames_of_the_game_in_front_reach_the_report()
    {
        _registry.Write(RegistryHive.LocalMachine, SessionMemory.DisplayClass + @"\0000", "DriverDesc", RegistryValueType.String, "NVIDIA GeForce RTX 4070");
        _registry.Write(RegistryHive.LocalMachine, SessionMemory.DisplayClass + @"\0000", "DriverVersion", RegistryValueType.String, "32.0.15.9144");
        await PlayAsync(() =>
        {
            Assert.True(_trace.IsOn);
            _memory.Take(Frames(42, 1000, 10), 42);
            _memory.Take(Frames(7, 1000, 2), 7);
        });

        var report = Assert.Single(_sessions.All);
        Assert.InRange(report.FpsAverage!.Value, 99, 101);
        Assert.Null(report.FpsNote);
        Assert.Equal("591.44", report.DriverVersion);
        Assert.Equal("Standard", report.Profile);
        Assert.Contains(" Hz", report.Screen, StringComparison.Ordinal);
        Assert.False(_trace.IsOn);
    }

    [Fact]
    public async Task Without_administrator_rights_the_report_says_why_frames_are_missing()
    {
        _trace.Refusal = "Frame rates need administrator rights.";
        await PlayAsync(() => { });

        var report = Assert.Single(_sessions.All);
        Assert.Null(report.FpsAverage);
        Assert.Equal("Frame rates need administrator rights.", report.FpsNote);
    }

    [Fact]
    public async Task Counting_can_be_switched_off_also_in_the_middle_of_a_game()
    {
        await PlayAsync(() =>
        {
            Assert.True(_trace.IsOn);
            var config = _config.Current;
            config.RecordFrames = false;
            _config.Save(config);
            Assert.False(_trace.IsOn);
        });

        var report = Assert.Single(_sessions.All);
        Assert.Null(report.FpsAverage);
        Assert.Null(report.FpsNote);
    }

    [Fact]
    public async Task A_second_game_starts_from_zero()
    {
        await PlayAsync(() => _memory.Take(Frames(42, 1000, 10), 42));
        await PlayAsync(() => _memory.Take(Frames(42, 1000, 20), 42));
        Assert.InRange(_sessions.All[0].FpsAverage!.Value, 49, 51);
        Assert.InRange(_sessions.All[1].FpsAverage!.Value, 99, 101);
    }

    private sealed class FakeTrace : ISystemTrace
    {
        public bool IsOn { get; private set; }

        public string? Refusal { get; set; }

        public string? StartFrames()
        {
            IsOn = Refusal is null;
            return Refusal;
        }

        public void StopFrames() => IsOn = false;

        public IReadOnlyList<FrameRecord> ReadFrames() => [];

        public string? StartTraffic() => null;

        public void StopTraffic()
        {
        }

        public IReadOnlyList<TrafficRecord> ReadTraffic() => [];
    }
}
