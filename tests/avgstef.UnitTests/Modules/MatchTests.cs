using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Core.Modules;
using avgstef.Modules.Gaming;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

public class MatchCheckTests
{
    private static LatencyResult Ping(params double?[] samples) => new("x", samples);

    private static readonly MatchFacts Good = new(false, 20_000, null, [new DisplayInfo("D", "M", true, 2560, 1440, 144, [60, 144], null, null, null)], false, 200L << 30, Ping(1, 1, 1), Ping(14, 15, 14), false);

    private static MatchPoint Point(MatchFacts facts, string name) => MatchCheck.Look(facts).Single(p => p.Name == name);

    [Fact]
    public void A_good_evening_is_one_line()
    {
        var points = MatchCheck.Look(Good);
        Assert.All(points, p => Assert.True(p.IsFine, $"{p.Name}: {p.Text}"));
        Assert.Equal("Ready. Have a good match!", MatchCheck.Summary(points));
    }

    [Fact]
    public void What_is_unknown_is_left_out_instead_of_guessed()
        => Assert.Empty(MatchCheck.Look(new MatchFacts(null, null, null, [], null, null, null, null, null)));

    [Fact]
    public void Each_trouble_is_named_with_its_way_out()
    {
        Assert.Contains("restart", Point(Good with { RestartWaiting = true }, "Restart").Text, StringComparison.Ordinal);
        Assert.StartsWith("Steam is loading", Point(Good with { Received = 12e6, Loader = "Steam" }, "Downloads").Text, StringComparison.Ordinal);
        Assert.Contains("Look at Steam", Point(Good with { Received = 12e6 }, "Downloads").Text, StringComparison.Ordinal);
        Assert.Equal(ModuleSections.Display, Point(Good with { Displays = [Good.Displays[0] with { CurrentRefreshRate = 60 }] }, "Refresh rate").Target);
        Assert.Equal(MatchCheck.UnmuteMicrophone, Point(Good with { MicrophoneMuted = true }, "Microphone").Target);
        Assert.False(Point(Good with { SystemDriveFree = 2L << 30 }, "Space on the Windows drive").IsFine);
        Assert.False(Point(Good with { OnBattery = true }, "Power").IsFine);
        Assert.Equal("2 things before you play", MatchCheck.Summary(MatchCheck.Look(Good with { OnBattery = true, MicrophoneMuted = true })));
    }

    [Fact]
    public void Trouble_at_home_and_on_the_line_are_told_apart()
    {
        Assert.Contains("between the PC and your router", Point(Good with { Internet = Ping(14, null, 15), Router = Ping(1, null, 40) }, "Connection").Text, StringComparison.Ordinal);
        Assert.Contains("from the line or the provider", Point(Good with { Internet = Ping(14, null, 15) }, "Connection").Text, StringComparison.Ordinal);
        Assert.Contains("delay jumps", Point(Good with { Internet = Ping(14, 80, 15, 90) }, "Connection").Text, StringComparison.Ordinal);
        Assert.Contains("neither does your router", Point(Good with { Internet = Ping(null, null), Router = Ping(null, null) }, "Connection").Text, StringComparison.Ordinal);
        Assert.True(Point(Good with { Internet = Ping(14, 22, 15) }, "Connection").IsFine);

        // A router that does not answer pings is no proof for or against the own network.
        Assert.DoesNotContain("own network", Point(Good with { Internet = Ping(14, null, 15), Router = Ping(null, null) }, "Connection").Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("VALORANT", true)]
    [InlineData("Tom Clancy's Rainbow Six Siege X", true)]
    [InlineData("Call of Duty®: Black Ops 7", true)]
    [InlineData("Hades II", false)]
    [InlineData("Trust No One", false)]
    [InlineData("Stardew Valley", false)]
    public void Games_with_a_strict_anti_cheat(string name, bool expected) => Assert.Equal(expected, AntiCheat.IsStrict(name));

    [Fact]
    public void Programs_are_found_by_name_the_risky_ones_first()
    {
        var found = AntiCheat.Running([new(1, "RTSS", null), new(2, "cheatengine-x86_64-SSE4-AVX2", null), new(3, "idapro_helper", null), new(4, "chrome", null), new(5, "RTSSHooksLoader64", null)]);
        Assert.Equal(["Cheat Engine", "RivaTuner Statistics Server"], found.Select(f => f.Name));
    }
}

public sealed class CleanMatchTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeRunningProcesses _processes = new();
    private readonly GamingConfigStore _config;
    private readonly GameBoostService _boost;
    private readonly Part _overlay = new();
    private readonly Part _fans = new();
    private readonly CleanMatchService _clean;

    public CleanMatchTests()
    {
        var paths = new FakeAppPaths(_temp.Path);
        paths.EnsureDirectoriesExist();
        _config = new GamingConfigStore(paths, NullLogger<GamingConfigStore>.Instance);
        var game = new GameInfo("riot:valorant", "VALORANT", GameLauncher.Custom, string.Empty, "/games/v.exe", null, null, null);
        var source = new FakePerformanceSource();
        _boost = new GameBoostService(new FakeLibraryScanner([game]), _processes, new FakePowerPlans(), new FakeRegistry(), new FakeSystemInfoProvider(), source, new LiveMonitorService(source, NullLogger<LiveMonitorService>.Instance),
            _config, new GameSessionStore(paths, NullLogger<GameSessionStore>.Instance), new BoostStateStore(paths, NullLogger<BoostStateStore>.Instance), new RecordingNotificationService(), new RecordingActivityLog(), TimeProvider.System, NullLogger<GameBoostService>.Instance);
        _boost.SetLibraryForTests([game]);
        _clean = new CleanMatchService([_overlay, _fans], _boost, _config, new RecordingActivityLog());
        _clean.Start();
    }

    public void Dispose()
    {
        _boost.Dispose();
        _temp.Dispose();
    }

    private async Task StartAsync()
    {
        _processes.Processes.Add(new RunningProcess(1, "v", "/games/v.exe"));
        await _boost.TickAsync();
    }

    private async Task EndAsync()
    {
        _processes.Processes.Clear();
        await _boost.TickAsync();
        await _boost.TickAsync();
    }

    [Fact]
    public async Task By_hand_it_lasts_for_one_match()
    {
        _clean.Toggle();
        Assert.True(_overlay.IsPaused && _fans.IsPaused);
        _boost.ApplyConfigToLibrary();
        Assert.True(_clean.IsOn);

        await StartAsync();
        Assert.True(_clean.IsOn);
        await EndAsync();

        Assert.False(_overlay.IsPaused || _fans.IsPaused);
        await StartAsync();
        Assert.False(_clean.IsOn);
    }

    [Fact]
    public async Task A_chosen_game_gets_it_every_time_and_it_can_be_ended_early()
    {
        var config = _config.Current;
        config.CleanGames.Add("riot:valorant");
        _config.Save(config);

        await StartAsync();
        Assert.True(_overlay.IsPaused);
        _clean.Toggle();
        _boost.ApplyConfigToLibrary();
        Assert.False(_overlay.IsPaused);
        await EndAsync();

        await StartAsync();
        Assert.True(_overlay.IsPaused);
        await EndAsync();
        Assert.False(_overlay.IsPaused);
    }

    private sealed class Part : IMatchPausable
    {
        public bool IsPaused { get; set; }
    }
}
