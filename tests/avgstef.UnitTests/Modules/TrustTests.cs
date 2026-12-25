using System.Diagnostics;
using System.Net;
using System.Net.Http;
using avgstef.App.Demo;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Maintenance;
using avgstef.Core.Notifications;
using avgstef.Core.Optimization;
using avgstef.Core.Performance;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using avgstef.Core.Updates;
using avgstef.Infrastructure.Networking;
using avgstef.Infrastructure.Persistence;
using avgstef.Infrastructure.Configuration;
using avgstef.Modules.Gaming;
using avgstef.Modules.Maintenance;
using avgstef.Modules.Optimization;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.Maintenance;
using avgstef.WindowsIntegration.Startup;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

/// <summary>Undo gives back exactly what was there, and only in places its own tweak lists.</summary>
public sealed class ExactUndoTests : IDisposable
{
    private const string KeyPath = @"SOFTWARE\Test\Settings";
    private readonly TempDirectory _temp = new();
    private readonly FakeRegistry _registry = new();
    private readonly InMemoryBackupStore _backups = new();

    public void Dispose() => _temp.Dispose();

    private static TweakDefinition Tweak(string key = KeyPath, params RegistryChange[] formerly)
        => new("test.tweak", "Test", "Test", "d", "b", "w", RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
            [new RegistryChange(RegistryHive.LocalMachine, key, "Value", RegistryValueType.DWord, 1, "0")]) { Formerly = formerly };

    private TweakEngine Engine() => new(_registry, _backups, new FakeSystemInfoProvider { Elevated = true }, NullLogger<TweakEngine>.Instance, TimeProvider.System);

    private static TweakBackupEntry Entry(string key, string name = "Value", string? value = "5", RegistryValueType? type = RegistryValueType.DWord, string? created = null)
        => new("test.tweak", RegistryHive.LocalMachine, key, name, value is not null, type, value, created, DateTimeOffset.Now);

    public static TheoryData<RegistryValueType, object> Values => new()
    {
        { RegistryValueType.DWord, 7 },
        { RegistryValueType.QWord, 5_000_000_000L },
        { RegistryValueType.String, "plain" },
        { RegistryValueType.ExpandString, @"%SystemRoot%\Temp" },
        { RegistryValueType.MultiString, new[] { "one", "two; three", "" } },
        { RegistryValueType.Binary, new byte[] { 0, 1, 255 } },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public async Task Every_type_comes_back_as_it_was(RegistryValueType type, object value)
    {
        _registry.Seed(RegistryHive.LocalMachine, KeyPath, "Value", type, value);

        Assert.True((await Engine().ApplyAsync(Tweak())).Succeeded);
        var undone = await Engine().RevertAsync(Tweak());

        Assert.True(undone.Succeeded, undone.Message);
        var now = _registry.Read(RegistryHive.LocalMachine, KeyPath, "Value");
        Assert.Equal(type, now.Type);
        Assert.Equal(value, now.Value);
    }

    [Theory]
    [MemberData(nameof(Values))]
    public async Task Every_type_survives_the_database(RegistryValueType type, object value)
    {
        using var journal = new SqliteChangeJournal(AppPaths.ForRoot(_temp.Path), NullLogger<SqliteChangeJournal>.Instance);
        await journal.SaveAsync([Entry(KeyPath, value: RegistryValueFormat.Store(value), type: type)]);

        var saved = Assert.Single(await journal.GetAsync("test.tweak"));

        Assert.Equal(value, RegistryValueFormat.Parse(saved.Type!.Value, saved.Value!));
    }

    [Fact]
    public async Task An_original_of_unknown_type_stops_the_tweak()
    {
        var registry = new UnknownTypeRegistry();
        var engine = new TweakEngine(registry, _backups, new FakeSystemInfoProvider { Elevated = true }, NullLogger<TweakEngine>.Instance, TimeProvider.System);

        var result = await engine.ApplyAsync(Tweak());

        Assert.False(result.Succeeded);
        Assert.Contains("Nothing was changed", result.Message, StringComparison.Ordinal);
        Assert.False(registry.Written);
    }

    [Theory]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Value", null)]
    [InlineData(KeyPath, "Other", null)]
    [InlineData(KeyPath + @"\Deeper", "Value", null)]
    [InlineData(KeyPath, "Value", @"SYSTEM")]
    [InlineData(KeyPath, "Value", @"SOFTWARE\Te")]
    [InlineData(KeyPath, "Value", "")]
    public async Task Planted_backups_are_never_written(string key, string name, string? created)
    {
        _registry.Seed(RegistryHive.LocalMachine, key, name, RegistryValueType.DWord, 1);
        await _backups.SaveAsync([Entry(key, name, "99", created: created)]);

        var result = await Engine().RevertAsync(Tweak());

        Assert.False(result.Succeeded);
        Assert.Equal(1, _registry.Read(RegistryHive.LocalMachine, key, name).Value);
    }

    [Fact]
    public async Task A_planted_entry_does_not_stop_the_real_ones()
    {
        _registry.Seed(RegistryHive.LocalMachine, KeyPath, "Value", RegistryValueType.DWord, 1);
        await _backups.SaveAsync([Entry(KeyPath), Entry(@"SYSTEM\Setup", "CmdLine", "evil.exe", RegistryValueType.String)]);

        Assert.True((await Engine().RevertAsync(Tweak())).Succeeded);

        Assert.Equal(5, _registry.Read(RegistryHive.LocalMachine, KeyPath, "Value").Value);
        Assert.False(_registry.KeyExists(RegistryHive.LocalMachine, @"SYSTEM\Setup"));
    }

    [Fact]
    public async Task Values_of_an_older_version_of_the_tweak_can_still_be_undone()
    {
        const string old = @"SOFTWARE\Test\Old";
        _registry.Seed(RegistryHive.LocalMachine, old, "Value", RegistryValueType.DWord, 1);
        await _backups.SaveAsync([Entry(old)]);

        Assert.True((await Engine().RevertAsync(Tweak(formerly: new RegistryChange(RegistryHive.LocalMachine, old, "Value", RegistryValueType.DWord, 1, "0")))).Succeeded);

        Assert.Equal(5, _registry.Read(RegistryHive.LocalMachine, old, "Value").Value);
    }

    [Fact]
    public void A_pattern_covers_exactly_one_level()
    {
        var tweak = Tweak(@"SYSTEM\Class\*\Fan");

        Assert.True(tweak.Owns(Entry(@"SYSTEM\Class\0001\Fan")));
        Assert.True(tweak.Owns(Entry(@"system\class\0001\fan", created: @"SYSTEM\Class\0001\Fan")));
        Assert.False(tweak.Owns(Entry(@"SYSTEM\Class\0001\More\Fan")));
        Assert.False(tweak.Owns(Entry(@"SYSTEM\Class\\Fan")));
    }

    [Fact]
    public async Task Keys_that_hold_something_else_by_now_stay()
    {
        _registry.Seed(RegistryHive.LocalMachine, "SOFTWARE", "x", RegistryValueType.DWord, 1);
        Assert.True((await Engine().ApplyAsync(Tweak())).Succeeded);
        _registry.Seed(RegistryHive.LocalMachine, @"SOFTWARE\Test", "Another program", RegistryValueType.DWord, 3);

        Assert.True((await Engine().RevertAsync(Tweak())).Succeeded);

        Assert.False(_registry.KeyExists(RegistryHive.LocalMachine, KeyPath));
        Assert.Equal(3, _registry.Read(RegistryHive.LocalMachine, @"SOFTWARE\Test", "Another program").Value);
    }

    [Fact]
    public async Task Backups_of_version_2_1_without_a_type_are_understood()
    {
        _registry.Seed(RegistryHive.LocalMachine, KeyPath, "Value", RegistryValueType.DWord, 1);
        await _backups.SaveAsync([Entry(KeyPath, value: "5000000000", type: null)]);
        Assert.True((await Engine().RevertAsync(Tweak())).Succeeded);
        Assert.Equal(5_000_000_000L, _registry.Read(RegistryHive.LocalMachine, KeyPath, "Value").Value);

        await _backups.SaveAsync([Entry(KeyPath, value: "System.Byte[]", type: null)]);
        var result = await Engine().RevertAsync(Tweak());
        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("Windows' own default", result.Message, StringComparison.Ordinal);
        Assert.False(_registry.Read(RegistryHive.LocalMachine, KeyPath, "Value").ValueExists);
    }

    [Fact]
    public async Task A_damaged_original_is_reported_and_kept()
    {
        _registry.Seed(RegistryHive.LocalMachine, KeyPath, "Value", RegistryValueType.DWord, 1);
        await _backups.SaveAsync([Entry(KeyPath, value: "not a number")]);

        Assert.False((await Engine().RevertAsync(Tweak())).Succeeded);
        Assert.NotEmpty(await _backups.GetAsync("test.tweak"));
    }

    private sealed class UnknownTypeRegistry : IRegistryAccess
    {
        public bool Written { get; private set; }

        public RegistryReadResult Read(RegistryHive hive, string keyPath, string valueName) => new(true, true, null, 1);

        public string? FindTopmostMissingKey(RegistryHive hive, string keyPath) => null;

        public void Write(RegistryHive hive, string keyPath, string valueName, RegistryValueType type, object value) => Written = true;

        public void DeleteValue(RegistryHive hive, string keyPath, string valueName) => Written = true;

        public void DeleteEmptyKeys(RegistryHive hive, string keyPath, string topmost) => Written = true;
    }
}

/// <summary>Fans and clocks after avgstef or the PC stopped without warning.</summary>
public sealed class SafeHandBackTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly RecordingCard _card = new();
    private readonly RecordingNotificationService _notifications = new();
    private readonly FakeAppPaths _paths;
    private readonly PerformanceConfigStore _store;
    private readonly string _marker;
    private PerformanceService? _service;

    public SafeHandBackTests()
    {
        _paths = new FakeAppPaths(_temp.Path);
        _paths.EnsureDirectoriesExist();
        _marker = Path.Combine(_paths.ConfigurationDirectory, "performance.active");
        _store = new PerformanceConfigStore(_paths, NullLogger<PerformanceConfigStore>.Instance);
    }

    public void Dispose()
    {
        _service?.Dispose();
        _temp.Dispose();
    }

    private PerformanceService Create()
    {
        var performance = new FakePerformanceSource();
        var boost = new GameBoostService(
            new FakeLibraryScanner([]), new FakeRunningProcesses(), new FakePowerPlans(), new FakeRegistry(), new FakeSystemInfoProvider(), performance,
            new LiveMonitorService(performance, NullLogger<LiveMonitorService>.Instance),
            new GamingConfigStore(_paths, NullLogger<GamingConfigStore>.Instance), new GameSessionStore(_paths, NullLogger<GameSessionStore>.Instance),
            new BoostStateStore(_paths, NullLogger<BoostStateStore>.Instance), _notifications, new RecordingActivityLog(), TimeProvider.System, NullLogger<GameBoostService>.Instance);
        return _service = new PerformanceService(_card, new DemoMotherboardFans(), new DemoPowerMode(), new DemoStress(), _store, boost, _notifications, new ImmediateDispatcher(), _paths, NullLogger<PerformanceService>.Instance);
    }

    private void UseOverclock() => _store.Update(c =>
    {
        c.Proven.Add(new GraphicsTuning { Core = 120, Memory = 400 });
        c.ProvenOn = "Test card";
        var profile = PerformanceProfiles.Create(PerformanceProfiles.Fast);
        profile.Id = "mine";
        profile.Graphics = new GraphicsTuning { Core = 120, Memory = 400 };
        c.Profiles.Add(profile);
        c.Active = "mine";
    });

    /// <summary>Leaves the mark of an avgstef that ended without goodbye.</summary>
    private void LeaveBehind(bool pcRestarted, string end = "")
    {
        File.WriteAllText(_marker, PerformanceGuard.Describe(1, new GraphicsTuning { Core = 120, Memory = 400 }) + end);
        File.SetLastWriteTimeUtc(_marker, pcRestarted ? DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64).AddMinutes(-5) : DateTime.UtcNow);
    }

    [Fact]
    public async Task What_an_ended_avgstef_left_behind_is_really_put_back()
    {
        LeaveBehind(pcRestarted: false);

        await Create().StartAsync();

        Assert.Equal(1, _card.ForcedResets);
        Assert.False(File.Exists(_marker));
        Assert.Null(_store.Current.Doubted);
    }

    [Fact]
    public async Task The_mark_stays_when_Windows_refuses_the_reset()
    {
        LeaveBehind(pcRestarted: false);
        _card.ResetError = "Windows lets only administrators do this.";

        var service = Create();
        await service.StartAsync();
        service.Dispose();

        Assert.True(File.Exists(_marker));
        Assert.Contains(_notifications.Posted, n => n.Severity == NotificationSeverity.Warning);
    }

    [Fact]
    public async Task After_a_crash_of_the_PC_the_overclock_waits_for_an_answer()
    {
        UseOverclock();
        LeaveBehind(pcRestarted: true);

        var service = Create();
        await service.StartAsync();

        Assert.NotNull(_store.Current.Doubted);
        Assert.False(_card.Applied.IsOverclocked);

        service.AnswerDoubt(useAgain: true);
        await Until(() => _card.Applied.Core == 120);
        Assert.Null(_store.Current.Doubted);
        await Until(() => PerformanceGuard.ReadMark(_marker).StartsWith(PerformanceGuard.Describe(Environment.ProcessId, _card.Applied), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Saying_no_takes_the_overclock_out_of_every_profile()
    {
        UseOverclock();
        LeaveBehind(pcRestarted: true);
        var service = Create();
        await service.StartAsync();

        service.AnswerDoubt(useAgain: false);

        var config = _store.Current;
        Assert.Null(config.Doubted);
        Assert.Empty(config.Proven);
        Assert.All(config.Profiles, p => Assert.False(p.Graphics.IsOverclocked));
    }

    [Fact]
    public async Task A_normal_end_of_Windows_is_no_crash()
    {
        UseOverclock();
        LeaveBehind(pcRestarted: true, ";ended");

        await Create().StartAsync();

        Assert.Null(_store.Current.Doubted);
        Assert.Equal(120, _card.Applied.Core);
    }

    [Fact]
    public async Task Clocks_tested_on_another_card_are_tested_again()
    {
        UseOverclock();
        _store.Update(c => c.ProvenOn = "Old card");

        await Create().StartAsync();

        Assert.Empty(_store.Current.Proven);
        Assert.Equal("Test card", _store.Current.ProvenOn);
        Assert.False(_card.Applied.IsOverclocked);
        Assert.Equal(120, _store.Current.Find("mine")!.Graphics.Core);
    }

    [Fact]
    public async Task The_mark_is_written_before_the_clocks_change()
    {
        UseOverclock();
        _card.OnApply = t => _card.MarkedFirst |= t.IsOverclocked && File.Exists(_marker);

        await Create().StartAsync();

        Assert.True(_card.MarkedFirst);
    }

    [Fact]
    public async Task Closing_puts_everything_back()
    {
        UseOverclock();
        var service = Create();
        await service.StartAsync();
        Assert.True(File.Exists(_marker));

        service.Dispose();

        Assert.Equal(1, _card.Resets);
        Assert.False(File.Exists(_marker));
    }

    [Fact]
    public async Task The_mark_stays_when_closing_could_not_reset_the_card()
    {
        UseOverclock();
        var service = Create();
        await service.StartAsync();
        _card.CloseError = "The graphics card does not answer.";

        service.Dispose();

        Assert.True(File.Exists(_marker));
    }

    [Fact]
    public async Task A_profile_that_is_refused_by_half_leaves_nothing_behind()
    {
        var service = Create();
        await service.StartAsync();
        _card.Refuse = t => t.Power == 60 ? "Clocks: refused" : null;

        _store.Update(c => c.Find(PerformanceProfiles.Standard)!.Graphics = new GraphicsTuning { Power = 60 });

        await Until(() => service.Problem is not null && _card.Resets == 1);
        await Until(() => !File.Exists(_marker));
        Assert.True(_card.Applied.IsDefault);
    }

    [Fact]
    public async Task The_mark_stays_when_a_refused_profile_cannot_be_put_back()
    {
        var service = Create();
        await service.StartAsync();
        _card.Refuse = t => t.Power == 60 ? "Clocks: refused" : null;
        _card.CloseError = "The graphics card does not answer.";

        _store.Update(c => c.Find(PerformanceProfiles.Standard)!.Graphics = new GraphicsTuning { Power = 60 });

        await Until(() => service.Problem is not null && _card.Resets == 1);
        await Task.Delay(100);
        Assert.True(File.Exists(_marker));
    }

    [Fact]
    public async Task The_last_of_two_quick_choices_wins_and_is_marked()
    {
        var service = Create();
        await service.StartAsync();
        _store.Update(c =>
        {
            c.Profiles.Add(new PerformanceProfile { Id = "a", Name = "A", Graphics = new GraphicsTuning { Power = 70 } });
            c.Profiles.Add(new PerformanceProfile { Id = "b", Name = "B", Graphics = new GraphicsTuning { Power = 60 } });
        });
        _card.OnApply = _ => Thread.Sleep(80);
        _card.Refuse = t => t.Power == 70 ? "refused" : null;

        service.Choose("a");
        await Task.Delay(20);
        service.Choose("b");

        await Until(() => _card.Applied.Power == 60 && service.Problem is null);
        await Task.Delay(300);
        Assert.Equal("b", service.Profile.Id);
        Assert.Equal(60, _card.Applied.Power);
        Assert.True(File.Exists(_marker));
    }

    [Fact]
    public async Task Fan_control_goes_on_after_the_hardware_library_failed()
    {
        var service = Create();
        await service.StartAsync();
        service.Choose(PerformanceProfiles.Quiet);
        await Until(() => _card.FanSet > 0);

        _card.Broken = true;
        await Task.Delay(1500);
        _card.Broken = false;
        var before = _card.FanSet;

        await Until(() => _card.FanSet > before);
    }

    [Fact]
    public async Task The_power_mode_from_before_is_kept_for_the_next_start()
    {
        var before = PerformanceGuard.Describe(1, new GraphicsTuning(), PowerMode.Balanced);
        File.WriteAllText(_marker, before + ";ended");

        var left = PerformanceGuard.ReadLeftover(_marker, DateTime.UtcNow.AddHours(-1));

        Assert.Equal(PowerMode.Balanced, left?.PowerBefore);
        Assert.True(left?.WindowsEnded);
        await Create().StartAsync();
        Assert.False(File.Exists(_marker));
    }

    [Fact]
    public void An_old_empty_mark_is_understood()
    {
        File.WriteAllText(_marker, string.Empty);

        var left = PerformanceGuard.ReadLeftover(_marker, DateTime.UtcNow.AddHours(-1));

        Assert.NotNull(left);
        Assert.True(left.Clocks.IsDefault);
        Assert.False(left.PcRestarted);
    }

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "It did not happen within ten seconds.");
            await Task.Delay(20);
        }
    }

    private sealed class RecordingCard : IGraphicsCard
    {
        public GraphicsLimits? Limits { get; } = new("Test card", true, 30, true, 50, 115, 220, true, -300, 300, -1000, 2000);

        public GraphicsTuning Applied { get; private set; } = new();

        public Action<GraphicsTuning>? OnApply { get; set; }

        public bool MarkedFirst { get; set; }

        public int Resets { get; private set; }

        public int ForcedResets { get; private set; }

        public string? ResetError { get; set; }

        /// <summary>What closing or taking back reports.</summary>
        public string? CloseError { get; set; }

        public Func<GraphicsTuning, string?>? Refuse { get; set; }

        /// <summary>The library throws, whatever it is asked.</summary>
        public volatile bool Broken;

        public int FanSet { get; private set; }

        public GraphicsReading Read() => Broken ? throw new InvalidOperationException("gone") : GraphicsReading.Empty;

        public string? SetFan(double? speed)
        {
            FanSet += Broken ? throw new InvalidOperationException("gone") : 1;
            return null;
        }

        public string? Apply(GraphicsTuning tuning)
        {
            OnApply?.Invoke(tuning);
            if (Refuse?.Invoke(tuning) is { } refused)
            {
                return refused;
            }

            Applied = tuning.Clone();
            return null;
        }

        public string? Reset()
        {
            Resets++;
            Applied = CloseError is null ? new GraphicsTuning() : Applied;
            return CloseError;
        }

        public string? ForceReset()
        {
            ForcedResets++;
            return ResetError;
        }
    }
}

/// <summary>A cleanup with administrator rights must not be led to other folders.</summary>
public sealed class SafeDeleteTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly WindowsSafeDelete _delete = new();

    public void Dispose() => _temp.Dispose();

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_temp.Path, name)).FullName;

    private static string OldFile(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-9));
        return path;
    }

    /// <summary>A junction, which every user can make.</summary>
    private static void Link(string path, string target)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{path}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public async Task A_folder_swapped_for_a_link_after_the_scan_loses_nothing()
    {
        var root = Folder("root");
        var victim = Folder("victim");
        OldFile(Folder(Path.Combine("root", "sub")), "keep.txt");
        var keep = OldFile(victim, "keep.txt");
        var service = new CleanupService([new CleanupRule("t", "T", "T", "Icon.Folder", [root], ["*"], TimeSpan.FromDays(1))], new FakeProcesses(), _delete, TimeProvider.System, NullLogger<CleanupService>.Instance);
        var scan = await service.ScanAsync();
        Assert.Equal(1, scan[0].FileCount);

        Directory.Delete(Path.Combine(root, "sub"), recursive: true);
        Link(Path.Combine(root, "sub"), victim);
        var report = await service.CleanAsync(scan);

        Assert.True(File.Exists(keep));
        Assert.Equal(1, report.Skipped);
        Assert.Equal(0, report.Deleted);
    }

    [Fact]
    public void Only_the_real_file_inside_the_root_is_deleted()
    {
        var root = Folder("root");
        var file = OldFile(root, "old.txt");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        var outside = OldFile(Folder("outside"), "old.txt");
        var real = _delete.ResolveFolder(root)!;

        Assert.True(_delete.TryDelete(file, real, isFolder: false));
        Assert.False(_delete.TryDelete(outside, real, isFolder: false));
        Assert.False(File.Exists(file));
        Assert.True(File.Exists(outside));
        Assert.Null(_delete.ResolveFolder(Path.Combine(root, "missing")));
    }

    [Fact]
    public void A_full_folder_is_not_deleted()
    {
        var full = Folder(Path.Combine("root", "full"));
        OldFile(full, "a.txt");
        var empty = Folder(Path.Combine("root", "empty"));
        var real = _delete.ResolveFolder(Folder("root"))!;

        Assert.Throws<IOException>(() => _delete.TryDelete(full, real, isFolder: true));
        Assert.True(_delete.TryDelete(empty, real, isFolder: true));
        Assert.True(Directory.Exists(full));
        Assert.False(Directory.Exists(empty));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\Temp", @"D:\Temp", false)]
    [InlineData(@"C:\Users\me\AppData\Local\Temp", @"C:\Windows\System32", true)]
    [InlineData(@"C:\Users\me\AppData\Local\Temp", @"C:\Windows", true)]
    [InlineData(@"C:\Users\me\AppData\Local\Temp", @"C:\", true)]
    [InlineData(@"C:\Users\me\AppData\Local\Temp", @"C:\Users\me", true)]
    [InlineData(@"C:\Windows\Temp", @"C:\Windows\Temp", false)]
    [InlineData(@"C:\Windows\Temp", @"C:\Users\me\Documents\Work", true)]
    public void Links_into_protected_folders_are_recognised(string root, string real, bool elsewhere)
        => Assert.Equal(elsewhere, CleanupService.LeadsElsewhere(root, real, [@"C:\Windows", @"C:\Program Files", @"C:\Users\me\Documents"]));
}

/// <summary>Switches that take protection away are no longer offered, and the list only claims what Windows really does.</summary>
public sealed class HonestCatalogTests
{
    private static readonly string[] RetiredIds =
    [
        "security.vbs", "security.cpu-mitigations", "security.exploit-protection", "security.protection-mode",
        "security.smartscreen", "security.tsx", "security.defender-loggers", "update.services-off", "gpu.amd-thermal-throttling",
    ];

    private readonly FakeRegistry _registry = new();
    private readonly InMemoryBackupStore _backups = new();

    private TweakEngine Engine() => new(_registry, _backups, new FakeSystemInfoProvider { Elevated = true }, NullLogger<TweakEngine>.Instance, TimeProvider.System, new FakeActionRunner());

    [Fact]
    public void Exactly_the_agreed_switches_are_retired_and_in_no_preset()
    {
        var retired = TweakCatalog.All.Where(t => t.IsRetired).ToList();

        Assert.Equal(RetiredIds.Order(), retired.Select(t => t.Id).Order());
        Assert.All(retired, t => Assert.Equal(TweakPreset.None, t.EffectivePresets));
        Assert.DoesNotContain(TweakCatalog.Offered, t => t.IsRetired);
    }

    [Fact]
    public async Task A_retired_switch_cannot_be_turned_on_but_still_be_undone()
    {
        var tweak = TweakCatalog.All.Single(t => t.Id == "security.protection-mode");
        var change = tweak.Changes[0];
        _registry.Seed(change.Hive, change.KeyPath, change.ValueName, RegistryValueType.DWord, 1);

        var refused = await Engine().ApplyAsync(tweak);
        Assert.False(refused.Succeeded);
        Assert.Contains("no longer offers", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1, _registry.Read(change.Hive, change.KeyPath, change.ValueName).Value);

        // Turned on with version 2.1.
        Assert.True((await Engine().ApplyAsync(tweak with { RetiredBecause = null })).Succeeded);
        Assert.True((await Engine().RevertAsync(tweak)).Succeeded);
        Assert.Equal(1, _registry.Read(change.Hive, change.KeyPath, change.ValueName).Value);
    }

    [Fact]
    public async Task The_game_priority_of_version_2_1_is_undone_completely()
    {
        var tweak = TweakCatalog.All.Single(t => t.Id == "cpu.games-task-priority");
        var old = tweak with { Changes = [.. tweak.Formerly, .. tweak.Changes], Formerly = [] };
        Assert.Equal(4, old.Changes.Count);
        foreach (var change in old.Changes)
        {
            _registry.Seed(change.Hive, change.KeyPath, change.ValueName, change.Type, change.Type == RegistryValueType.DWord ? 3 : "Before");
        }

        Assert.True((await Engine().ApplyAsync(old)).Succeeded);
        var status = Assert.Single(await Engine().GetStatusAsync([tweak]));
        Assert.Equal(TweakState.Applied, status.State);
        Assert.True((await Engine().RevertAsync(tweak)).Succeeded);

        Assert.All(old.Changes, c => Assert.Equal(c.Type == RegistryValueType.DWord ? 3 : (object)"Before", _registry.Read(c.Hive, c.KeyPath, c.ValueName).Value));
    }

    [Fact]
    public void Values_that_Windows_ignores_are_not_written()
    {
        var all = TweakCatalog.All.SelectMany(t => t.Changes).ToList();

        Assert.All(all.Where(c => c.ValueName == "SystemResponsiveness"), c => Assert.InRange((int)c.Value, 10, 100));
        Assert.DoesNotContain(all, c => c.ValueName is "SFIO Priority" or "GPU Priority");
    }

    [Fact]
    public void No_text_speaks_of_scripts_that_strangers_do_not_know()
        => Assert.All(TweakCatalog.All, t => Assert.DoesNotContain(" scripts", $"{t.Description} {t.Benefit} {t.Drawbacks} {t.Caution}", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Fans and clocks after a restart: the start task and what the user is told about it.</summary>
public sealed class ElevatedStartTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    [Fact]
    public void The_task_starts_the_program_with_full_rights_normal_priority_and_no_time_limit()
    {
        var xml = ElevatedStartTask.BuildXml(@"C:\Program Files\avgstef & more\avgstef.exe", Sid, "--autostart");

        Assert.Equal(@"C:\Program Files\avgstef & more\avgstef.exe", ElevatedStartTask.Command(xml));
        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml, StringComparison.Ordinal);
        Assert.Contains("<LogonType>InteractiveToken</LogonType>", xml, StringComparison.Ordinal);
        Assert.Contains("<Priority>5</Priority>", xml, StringComparison.Ordinal);
        Assert.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", xml, StringComparison.Ordinal);
        Assert.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", xml, StringComparison.Ordinal);
        Assert.Contains($"<UserId>{Sid}</UserId>", xml, StringComparison.Ordinal);
        Assert.Null(ElevatedStartTask.Command("<broken"));
    }

    [Fact]
    public void Only_programs_that_others_cannot_change_may_start_with_full_rights()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        Assert.True(ElevatedStartTask.IsProtected(Path.Combine(programs, "avgstef", "avgstef.exe")));
        Assert.False(ElevatedStartTask.IsProtected(Path.Combine(programs, "..", "Users", "me", "avgstef.exe")));
        Assert.False(ElevatedStartTask.IsProtected(programs + " (mine)" + Path.DirectorySeparatorChar + "avgstef.exe"));
        Assert.False(ElevatedStartTask.IsProtected(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "avgstef", "avgstef.exe")));
        Assert.False(ElevatedStartTask.IsProtected("avgstef.exe"));
        Assert.False(ElevatedStartTask.IsProtected(null));
        Assert.Throws<InvalidOperationException>(() => ElevatedStartTask.TurnOn(@"D:\avgstef.exe", Sid, "--autostart"));
    }

    [Fact]
    public async Task One_click_turns_on_the_start_with_Windows_as_well()
    {
        var settings = new FakeSettingsService();
        var page = new ElevatedStartViewModel(new DemoStartupRegistration(), settings);
        await page.RefreshAsync();
        Assert.False(page.IsOn);

        await page.ChangeCommand.ExecuteAsync(null);

        Assert.True(page.IsOn);
        Assert.True(settings.Current.StartWithWindows);
        Assert.Contains("come back when Windows starts", page.Text, StringComparison.Ordinal);

        await page.ChangeCommand.ExecuteAsync(null);
        Assert.False(page.IsOn);
        Assert.True(settings.Current.StartWithWindows);
    }

    [Fact]
    public async Task Without_an_installation_for_all_users_the_page_says_what_to_do()
    {
        var page = new ElevatedStartViewModel(new UnprotectedStart(), new FakeSettingsService());

        await page.RefreshAsync();

        Assert.False(page.CanChange);
        Assert.False(page.ChangeCommand.CanExecute(null));
        Assert.Contains("Install for all users", page.Text, StringComparison.Ordinal);
    }

    private sealed class UnprotectedStart : IStartupRegistration
    {
        public bool IsSupported => true;

        public bool CanStartElevated => false;

        public bool StartsElevated => false;

        public void Sync(bool enabled)
        {
        }

        public Task<avgstef.Core.Results.OperationResult> SetElevatedAsync(bool on) => throw new InvalidOperationException();
    }
}

/// <summary>Downloads stay on known addresses and within their size.</summary>
public sealed class CheckedDownloadTests
{
    private static readonly string[] Hosts = ["store.example", ".cdn.example"];

    private static CheckedDownloads Create(params (string Address, HttpResponseMessage Answer)[] answers)
        => new(new FixedAnswers(answers.ToDictionary(a => a.Address, a => a.Answer)), "avgstef/1.0");

    private static HttpResponseMessage Redirect(string to)
    {
        var answer = new HttpResponseMessage(HttpStatusCode.Found);
        answer.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
        return answer;
    }

    private static HttpResponseMessage Data(int bytes, bool withLength = true)
    {
        var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = withLength ? new ByteArrayContent(new byte[bytes]) : new StreamContent(new Unsized(new byte[bytes])) };
        return answer;
    }

    [Fact]
    public async Task Redirects_are_followed_only_to_known_addresses()
    {
        using var downloads = Create(
            ("https://store.example/a", Redirect("/b")),
            ("https://store.example/b", Redirect("https://eu.cdn.example/c")),
            ("https://eu.cdn.example/c", Data(5)),
            ("https://store.example/bad", Redirect("https://evil.example/x")),
            ("https://store.example/plain", Redirect("http://store.example/b")),
            ("https://store.example/loop", Redirect("/loop")));

        Assert.Equal(5, (await downloads.GetAsync(new Uri("https://store.example/a"), Hosts, 10))!.Length);
        foreach (var bad in new[] { "https://store.example/bad", "https://store.example/plain", "https://store.example/loop", "https://cdn.example/x", "https://evilstore.example/x", "http://store.example/b", "file:///C:/Windows/win.ini" })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => downloads.GetAsync(new Uri(bad), Hosts, 10));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Too_large_answers_are_refused_even_without_an_announced_length(bool withLength)
    {
        using var downloads = Create(("https://store.example/big", Data(200_000, withLength)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => downloads.GetAsync(new Uri("https://store.example/big"), Hosts, 100_000));
    }

    [Fact]
    public async Task A_missing_page_is_no_error()
    {
        using var downloads = Create();
        Assert.Null(await downloads.GetAsync(new Uri("https://store.example/none"), Hosts, 10));
    }

    internal sealed class FixedAnswers(Dictionary<string, HttpResponseMessage> answers) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answers.GetValueOrDefault(request.RequestUri!.AbsoluteUri) ?? new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class Unsized(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}

public sealed class AppUpdateTests
{
    private const string Address = "https://api.github.com/repos/avgstef/control-center/releases/latest";

    private static string Release(string tag, string page = "https://github.com/avgstef/control-center/releases/tag/x", bool draft = false)
        => $$"""{"tag_name":"{{tag}}","html_url":"{{page}}","draft":{{(draft ? "true" : "false")}},"prerelease":false}""";

    [Theory]
    [InlineData("v2.3.0", "2.2.0", true)]
    [InlineData("2.2.1", "2.2.0", true)]
    [InlineData("v2.2.0", "2.2.0", false)]
    [InlineData("Release1.0", "2.2.0", false)]
    [InlineData("v2.10", "2.9.5", true)]
    public void Versions_are_compared_as_numbers(string tag, string current, bool newer)
        => Assert.Equal(newer, AppRelease.Parse(Release(tag))!.IsNewerThan(current));

    [Fact]
    public void Answers_that_are_no_release_of_avgstef_are_ignored()
    {
        Assert.Null(AppRelease.Parse(Release("v9.0", "https://evil.example/avgstef/control-center/releases/")));
        Assert.Null(AppRelease.Parse(Release("v9.0", draft: true)));
        Assert.Null(AppRelease.Parse(Release("latest")));
        Assert.Null(AppRelease.Parse("[]"));
        Assert.Null(AppRelease.Parse("<html>"));
    }

    [Fact]
    public async Task A_new_version_is_told_once_and_the_switch_is_respected()
    {
        var notifications = new RecordingNotificationService();
        var settings = new FakeSettingsService();
        var time = TimeProvider.System;
        AppUpdateService Create() => new(
            new CheckedDownloads(new CheckedDownloadTests.FixedAnswers(new() { [Address] = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Release("v2.3.0")) } }), "avgstef/2.2.0"),
            settings, notifications, new FakeShellLauncher(), time, NullLogger<AppUpdateService>.Instance, "2.2.0");

        var off = settings.Current;
        off.CheckForNewVersion = false;
        await settings.SaveAsync(off);
        await Create().CheckIfDueAsync();
        Assert.Empty(notifications.Posted);

        var on = settings.Current;
        on.CheckForNewVersion = true;
        await settings.SaveAsync(on);
        var service = Create();
        await service.CheckIfDueAsync();
        Assert.Single(notifications.Posted);
        Assert.Equal(new Version(2, 3, 0), service.Available!.Version);

        await Create().CheckIfDueAsync();
        Assert.True((await Create().CheckAsync()).Succeeded);
        Assert.Single(notifications.Posted);
    }
}

public sealed class ClearErrorTests
{
    [Fact]
    public void Known_errors_are_explained_and_unknown_ones_keep_their_text()
    {
        Assert.Contains("administrator", PlainError.Explain(new UnauthorizedAccessException("Access to the path 'C:\\x' is denied.")), StringComparison.Ordinal);
        Assert.Contains("missing", PlainError.Explain(new FileNotFoundException("Could not find file 'C:\\x'.")), StringComparison.Ordinal);
        Assert.Contains("Another program", PlainError.Explain(new IOException("in use", unchecked((int)0x80070020))), StringComparison.Ordinal);
        Assert.Equal("Something special.", PlainError.Explain(new AggregateException(new InvalidOperationException("Something special.\r\nMore"))));
    }

    [Fact]
    public void One_error_is_survived_but_many_or_deep_ones_are_not()
    {
        var now = DateTimeOffset.Now;
        var policy = new CrashPolicy();
        Assert.Equal(CrashPolicy.Step.GoOn, policy.Decide(new InvalidOperationException(), now));
        Assert.Equal(CrashPolicy.Step.GoOn, policy.Decide(new InvalidOperationException(), now.AddSeconds(5)));
        Assert.Equal(CrashPolicy.Step.GoOn, policy.Decide(new InvalidOperationException(), now.AddMinutes(5)));
        Assert.Equal(CrashPolicy.Step.GoOn, policy.Decide(new InvalidOperationException(), now.AddMinutes(5).AddSeconds(1)));
        Assert.Equal(CrashPolicy.Step.StartAgain, policy.Decide(new InvalidOperationException(), now.AddMinutes(5).AddSeconds(2)));
        Assert.Equal(CrashPolicy.Step.StartAgain, new CrashPolicy().Decide(new OutOfMemoryException(), now));
    }

    [Fact]
    public void A_report_holds_the_program_s_own_words_but_nothing_personal()
    {
        static string Line(string template, string message, IReadOnlyList<KeyValuePair<string, object?>> values, Exception? error = null)
            => avgstef.Infrastructure.Logging.JsonLinesFileLoggerProvider.FormatLine(DateTimeOffset.Now, Microsoft.Extensions.Logging.LogLevel.Warning, "avgstef.App.Services.Secret", default, message, error,
                [.. values, new("{OriginalFormat}", template)]);

        Exception failure;
        try
        {
            throw new IOException(@"C:\Users\stefan\secret.txt is gone");
        }
        catch (IOException ex)
        {
            failure = ex;
        }

        var report = avgstef.Infrastructure.Logging.ProblemReport.Build(
            ["avgstef: 2.2.0"],
            [
                Line("Game started: {Game} after {Minutes:0} min", "Game started: Elden Ring after 5 min", [new("Game", "Elden Ring"), new("Minutes", 5)]),
                Line("Opened {Path}", @"Opened C:\Users\stefan", [new("Path", @"C:\Users\stefan")], failure),
                "not json",
            ],
            DateTimeOffset.Now);

        Assert.Contains("Game started: - after 5 min", report, StringComparison.Ordinal);
        Assert.Contains("System.IO.IOException", report, StringComparison.Ordinal);
        Assert.Contains(nameof(A_report_holds_the_program_s_own_words_but_nothing_personal), report, StringComparison.Ordinal);
        foreach (var secret in new[] { "stefan", "Elden", "secret.txt", ":\\", "not json" })
        {
            Assert.DoesNotContain(secret, report, StringComparison.OrdinalIgnoreCase);
        }
    }
}

public sealed class GameScreenTests
{
    private static readonly PixelArea Second = new(-2560, 100, 2560, 1440);

    [Fact]
    public void Corners_and_middle_are_right_on_a_monitor_left_of_the_main_one()
    {
        Assert.Equal((-2554, 106), Second.Corner(left: true, top: true, 300, 80, 6));
        Assert.Equal((-306, 1454), Second.Corner(left: false, top: false, 300, 80, 6));
        Assert.Equal((-1380, 720), Second.Middle(200));
    }

    [Fact]
    public void Only_a_window_that_fills_the_monitor_counts_as_a_full_screen_game()
    {
        Assert.True(Second.Covers(Second));
        Assert.True(new PixelArea(-2561, 99, 2562, 1442).Covers(Second));
        Assert.False(new PixelArea(-2560, 100, 2560, 1400).Covers(Second));
    }
}
