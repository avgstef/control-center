using avgstef.App.ViewModels;
using avgstef.Core.Changes;
using avgstef.Core.Crashes;
using avgstef.Core.Gaming;
using avgstef.Core.Software;
using avgstef.Modules.Changes;
using avgstef.Modules.Crashes;
using avgstef.Modules.Gaming;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

/// <summary>From the text Windows writes down to an explanation that keeps facts and likelihood apart.</summary>
public sealed class CrashTests : IDisposable
{
    private const string Head = """<Events><Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='{0}'/><EventID{3}>{1}</EventID><TimeCreated SystemTime='{2}'/></System><EventData>{4}</EventData></Event></Events>""";

    private readonly TempDirectory _temp = new();
    private readonly GameSessionStore _sessions;
    private readonly ChangeHistoryStore _changes;
    private readonly PerformanceConfigStore _performance;

    public CrashTests()
    {
        var paths = new FakeAppPaths(_temp.Path);
        paths.EnsureDirectoriesExist();
        _sessions = new GameSessionStore(paths, NullLogger<GameSessionStore>.Instance);
        _changes = new ChangeHistoryStore(paths, NullLogger<ChangeHistoryStore>.Instance);
        _performance = new PerformanceConfigStore(paths, NullLogger<PerformanceConfigStore>.Instance);
    }

    private static readonly GameInfo Game = new("steam:1", "Neon Racer", GameLauncher.Steam, @"D:\Steam\steamapps\common\Neon Racer", @"D:\Steam\steamapps\common\Neon Racer\racer.exe", null, null, null);

    public void Dispose() => _temp.Dispose();

    private static string Xml(string provider, int id, string at, params string[] data)
        => string.Format(System.Globalization.CultureInfo.InvariantCulture, Head, provider, id, at, " Qualifiers='0'", string.Concat(data.Select(d => d.Split('=') is [var name, var value] ? $"<Data Name='{name}'>{value}</Data>" : $"<Data>{d}</Data>")));

    private static IReadOnlyList<Crash> Read(params string[] xml) => CrashReader.Read(xml.SelectMany(CrashService.Parse));

    [Fact]
    public void A_blue_screen_and_the_unexpected_end_are_one_crash()
    {
        var crash = Assert.Single(Read(
            Xml("Microsoft-Windows-Kernel-Power", 41, "2026-12-20T18:00:05.123Z", "BugcheckCode=278", "PowerButtonTimestamp=0"),
            Xml("Microsoft-Windows-WER-SystemErrorReporting", 1001, "2026-12-20T18:00:40Z", "param1=0x00000116 (0xffff, 0x0)", "param2=C:\\Windows\\MEMORY.DMP")));

        Assert.Equal(CrashKind.BlueScreen, crash.Kind);
        Assert.Contains("0x00000116", crash.Recorded[0], StringComparison.Ordinal);
        Assert.Equal(Suspect.GraphicsDriver, crash.Suspects[0]);
    }

    [Fact]
    public void A_blue_screen_without_its_partner_still_counts()
    {
        var crash = Assert.Single(Read(Xml("Microsoft-Windows-WER-SystemErrorReporting", 1001, "2026-12-20T18:00:40Z", "param1=0x00000124 (0x0)")));
        Assert.Equal(Suspect.Processor, crash.Suspects[0]);
    }

    [Fact]
    public void A_sudden_end_and_a_held_button_are_told_apart()
    {
        Assert.Contains("without a warning", Assert.Single(Read(Xml("Microsoft-Windows-Kernel-Power", 41, "2026-12-20T18:00:05Z", "BugcheckCode=0", "PowerButtonTimestamp=0"))).Title, StringComparison.Ordinal);
        var held = Assert.Single(Read(Xml("Microsoft-Windows-Kernel-Power", 41, "2026-12-20T18:00:05Z", "BugcheckCode=0", "PowerButtonTimestamp=133000000000000000")));
        Assert.Contains("button", held.Title, StringComparison.Ordinal);
        Assert.Empty(held.Suspects);
    }

    [Fact]
    public void An_unknown_code_is_said_to_be_unknown()
    {
        var crash = Assert.Single(Read(Xml("Microsoft-Windows-WER-SystemErrorReporting", 1001, "2026-12-20T18:00:40Z", "param1=0x00000abc (0x0)")));
        Assert.Contains("does not know this code", crash.Recorded[1], StringComparison.Ordinal);
        Assert.StartsWith("Unknown.", new CrashItem(new ExplainedCrash(crash, [], null)).Likely, StringComparison.Ordinal);
    }

    [Fact]
    public void A_game_crash_names_the_driver_it_happened_in_and_repeats_are_counted()
    {
        string One(string at) => Xml("Application Error", 1000, at, "racer.exe", "1.0", "0", "nvwgf2umx.dll", "32.0", "0", "c0000005", "0x1", "0x2", "0x3", @"D:\Steam\steamapps\common\Neon Racer\racer.exe", "x");
        var crash = Assert.Single(Read(One("2026-12-20T12:00:00Z"), One("2026-12-20T12:30:00Z")));

        Assert.Equal(2, crash.Count);
        Assert.Contains("belongs to NVIDIA’s graphics driver", crash.Recorded[1], StringComparison.Ordinal);
        Assert.Equal([Suspect.GraphicsDriver], crash.Suspects);
    }

    [Fact]
    public void Newer_Windows_versions_name_the_values()
    {
        var crash = Assert.Single(Read(Xml("Application Error", 1000, "2026-12-20T18:00:00Z", "AppName=racer.exe", "ModuleName=ntdll.dll", "ExceptionCode=c0000374", "AppPath=C:\\racer.exe")));
        Assert.Empty(crash.Suspects);
        Assert.Equal(@"C:\racer.exe", crash.ProgramPath);
    }

    [Fact]
    public void Corrected_hardware_errors_sound_different_from_fatal_ones()
    {
        Assert.Contains("corrected", Assert.Single(Read(Xml("Microsoft-Windows-WHEA-Logger", 17, "2026-12-20T18:00:00Z"))).Title, StringComparison.Ordinal);
        Assert.Contains("reported an error", Assert.Single(Read(Xml("Microsoft-Windows-WHEA-Logger", 18, "2026-12-20T18:00:00Z"))).Title, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Events></Events>")]
    [InlineData("<Events><Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System/></Event></Events>")]
    public void An_empty_log_is_no_crash(string xml) => Assert.Empty(CrashService.Parse(xml));

    [Fact]
    public void What_was_going_on_is_added_as_a_fact_not_as_a_cause()
    {
        var at = new DateTimeOffset(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        GameSessionReport Session(int daysAgo, string driver) => new() { GameId = "steam:1", GameName = "Neon Racer", Started = at.AddDays(-daysAgo).AddHours(-1), Ended = at.AddDays(-daysAgo).AddSeconds(30), Profile = "Fast", DriverVersion = driver, GpuTemperaturePeak = 91 };
        _sessions.Add(Session(2, "581.80"));
        _sessions.Add(Session(0, "591.44"));
        _changes.Update(h => h.Entries.AddRange(
        [
            new ChangeEntry { Kind = ChangeKind.Tweak, Target = "a", Name = "Game Mode", At = at.AddHours(-5) },
            new ChangeEntry { Kind = ChangeKind.Tweak, Target = "b", Name = "Old one", At = at.AddDays(-9) },
            new ChangeEntry { Kind = ChangeKind.Tweak, Target = "c", Name = "Undone", At = at.AddHours(-6), UndoneAt = at.AddHours(-4) },
        ]));
        var service = new CrashService(new NoRunner(), _sessions, _changes, _performance, NullLogger<CrashService>.Instance);

        var explained = service.Explain(new Crash(CrashKind.Program, at, "racer crashed", ["x"], [], "racer.exe", @"D:\Steam\steamapps\common\Neon Racer\racer.exe"), [Game]);

        Assert.Equal("Neon Racer", explained.Game);
        Assert.True(explained.IsImportant);
        Assert.Contains(explained.Around, a => a.StartsWith("Neon Racer was running with the Fast profile", StringComparison.Ordinal));
        Assert.Contains(explained.Around, a => a.Contains("591.44 instead of 581.80", StringComparison.Ordinal));
        Assert.Contains(explained.Around, a => a.Contains("91 °C", StringComparison.Ordinal));
        Assert.Contains("5 hours before, avgstef changed: Game Mode.", explained.Around);
        Assert.DoesNotContain(explained.Around, a => a.Contains("Old one", StringComparison.Ordinal) || a.Contains("Undone", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Both_logs_are_read_with_Windows_own_tool_and_a_refusal_is_said()
    {
        var runner = new NoRunner();
        var service = new CrashService(runner, _sessions, _changes, _performance, NullLogger<CrashService>.Instance);
        Assert.Empty(await service.ReadAsync([]));
        Assert.Equal(["System", "Application"], runner.Calls.Select(c => c[1]));
        Assert.All(runner.Calls, c => Assert.Equal("qe", c[0]));

        runner.Code = 5;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReadAsync([]));
    }

    private sealed class NoRunner : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public int Code { get; set; }

        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            Calls.Add(arguments);
            return Task.FromResult(new ProcessResult(Code, "<Events></Events>", "Access is denied."));
        }
    }
}
