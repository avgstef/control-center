using System.Text;
using avgstef.App.Services;
using avgstef.Core.Configuration;
using avgstef.Core.Optimization;
using avgstef.Core.Performance;
using avgstef.Core.Recovery;
using avgstef.Core.Software;
using avgstef.Core.Updates;
using avgstef.Infrastructure.Configuration;
using avgstef.Modules.Gaming;
using avgstef.Modules.Optimization;
using avgstef.Modules.Recovery;
using avgstef.UnitTests.App;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.Software;
using avgstef.WindowsIntegration.Startup;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

/// <summary>Undo for places that appeared later, and undo of everything for the uninstaller.</summary>
public sealed class CompleteUndoTests
{
    private const string Cards = @"SYSTEM\Class\Display";

    private readonly FakeRegistry _registry = new();
    private readonly InMemoryBackupStore _backups = new();

    private static readonly TweakDefinition Pattern = Tweak("test.cards", new RegistryChange(RegistryHive.LocalMachine, Cards + @"\*", "Value", RegistryValueType.DWord, 1, "not set", RequiresKey: true));

    private static TweakDefinition Tweak(string id, params RegistryChange[] changes)
        => new(id, id, "Test", "d", "b", "x", RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate, changes);

    private TweakEngine Engine() => new(_registry, _backups, new FakeSystemInfoProvider { Elevated = true }, NullLogger<TweakEngine>.Instance, TimeProvider.System);

    [Fact]
    public async Task A_card_that_was_added_later_gets_its_own_original_back()
    {
        _registry.Seed(RegistryHive.LocalMachine, Cards + @"\0000", "Value", RegistryValueType.DWord, 5);
        var engine = Engine();
        Assert.True((await engine.ApplyAsync(Pattern)).Succeeded);
        _registry.Seed(RegistryHive.LocalMachine, Cards + @"\0001", "Value", RegistryValueType.DWord, 7);

        Assert.True((await engine.ApplyAsync(Pattern)).Succeeded);
        Assert.True((await engine.RevertAsync(Pattern)).Succeeded);

        Assert.Equal(5, _registry.Read(RegistryHive.LocalMachine, Cards + @"\0000", "Value").Value);
        Assert.Equal(7, _registry.Read(RegistryHive.LocalMachine, Cards + @"\0001", "Value").Value);
    }

    [Fact]
    public async Task Applying_again_never_saves_its_own_value_as_the_original()
    {
        _registry.Seed(RegistryHive.LocalMachine, Cards + @"\0000", "Value", RegistryValueType.DWord, 5);
        var engine = Engine();
        await engine.ApplyAsync(Pattern);
        _registry.Seed(RegistryHive.LocalMachine, Cards + @"\0001", "Value", RegistryValueType.DWord, 1);

        await engine.ApplyAsync(Pattern);

        Assert.Equal("5", Assert.Single(await _backups.GetAsync(Pattern.Id)).Value);
    }

    [Fact]
    public async Task A_failed_second_try_keeps_the_first_original()
    {
        _registry.Seed(RegistryHive.LocalMachine, Cards + @"\0000", "Value", RegistryValueType.DWord, 5);
        var engine = Engine();
        await engine.ApplyAsync(Pattern);
        // Windows put another value there, and now refuses the change.
        _registry.Seed(RegistryHive.LocalMachine, Cards + @"\0000", "Value", RegistryValueType.DWord, 3);
        _registry.FailWrite = (_, _) => true;

        Assert.False((await engine.ApplyAsync(Pattern)).Succeeded);

        Assert.Equal("5", Assert.Single(await _backups.GetAsync(Pattern.Id)).Value);
    }

    [Fact]
    public async Task Undoing_everything_goes_on_after_a_failure_and_says_what_is_left()
    {
        var first = Tweak("test.first", new RegistryChange(RegistryHive.CurrentUser, @"Software\First", "Value", RegistryValueType.DWord, 1, "0"));
        var second = Tweak("test.second", new RegistryChange(RegistryHive.CurrentUser, @"Software\Second", "Value", RegistryValueType.DWord, 1, "0"));
        _registry.Seed(RegistryHive.CurrentUser, @"Software\First", "Value", RegistryValueType.DWord, 4);
        _registry.Seed(RegistryHive.CurrentUser, @"Software\Second", "Value", RegistryValueType.DWord, 6);
        var engine = Engine();
        await engine.ApplyAsync(first);
        await engine.ApplyAsync(second);
        await _backups.SaveAsync([new TweakBackupEntry("from.the.future", RegistryHive.CurrentUser, "K", "V", false, null, null, null, DateTimeOffset.Now)]);
        _registry.FailWrite = (path, _) => path.EndsWith("Second", StringComparison.Ordinal);
        var reset = new TweakReset(engine, _backups, [first, second]);

        var steps = await reset.UndoAsync();

        Assert.Equal(3, steps.Count);
        Assert.True(steps.Single(s => s.Id == first.Id).Result.Succeeded);
        Assert.False(steps.Single(s => s.Id == second.Id).Result.Succeeded);
        Assert.False(steps.Single(s => s.Id == "from.the.future").Result.Succeeded);
        Assert.Equal(4, _registry.Read(RegistryHive.CurrentUser, @"Software\First", "Value").Value);
        Assert.Equal(2, await reset.CountAsync());
    }
}

/// <summary>Backups that are restored with administrator rights must be the ones avgstef wrote.</summary>
public sealed class ProtectedBackupTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeRegistry _registry = new();
    private readonly ToolRunner _runner = new();
    private readonly FakeSystemInfoProvider _system = new() { Elevated = true };

    public void Dispose() => _temp.Dispose();

    private RecoveryService Create()
        => new(AppPaths.ForRoot(_temp.Path), _runner, _registry, new TweakEngine(_registry, new InMemoryBackupStore(), _system, NullLogger<TweakEngine>.Instance, TimeProvider.System),
            new FakeSettingsService(), new InMemoryRemovalStore(), _system, NullLogger<RecoveryService>.Instance, TimeProvider.System);

    private async Task<(RecoveryService Service, BackupEntry Entry)> BackUpAsync()
    {
        var change = TweakCatalog.All.SelectMany(t => t.Changes).First(c => !c.IsPattern && c.Hive == RegistryHive.LocalMachine);
        _registry.Seed(change.Hive, change.KeyPath, change.ValueName, RegistryValueType.DWord, 1);
        var service = Create();
        var result = await service.BackupRegistryAsync();
        Assert.True(result.Succeeded, result.Message);
        return (service, service.ListBackups().Single());
    }

    private int Imports => _runner.Calls.Count(c => c.Args[0] is "import" or "/add-driver");

    [Fact]
    public async Task An_untouched_backup_is_restored()
    {
        var (service, entry) = await BackUpAsync();

        Assert.True((await service.RestoreRegistryAsync(entry)).Succeeded);
        Assert.True(Imports > 0);
    }

    [Fact]
    public async Task A_changed_backup_is_refused()
    {
        var (service, entry) = await BackUpAsync();
        File.AppendAllText(Directory.GetFiles(entry.Path)[0], "\"Shell\"=\"evil.exe\"\r\n");

        var result = await service.RestoreRegistryAsync(entry);

        Assert.False(result.Succeeded);
        Assert.Contains("changed", result.Message, StringComparison.Ordinal);
        Assert.Equal(0, Imports);
    }

    [Fact]
    public async Task An_added_file_is_refused()
    {
        var (service, entry) = await BackUpAsync();
        File.WriteAllText(Path.Combine(entry.Path, "99-extra.reg"), "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\X]\r\n");

        Assert.False((await service.RestoreRegistryAsync(entry)).Succeeded);
        Assert.Equal(0, Imports);
    }

    [Fact]
    public async Task A_backup_without_a_fingerprint_is_refused_with_the_way_out()
    {
        var folder = Path.Combine(_temp.Path, "old");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "01.reg"), "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\X]\r\n");

        var result = await Create().RestoreRegistryAsync(new BackupEntry(BackupKind.Registry, folder, DateTimeOffset.Now, 1, 1));

        Assert.False(result.Succeeded);
        Assert.Contains(folder, result.Message, StringComparison.Ordinal);
        Assert.Equal(0, Imports);
    }

    [Fact]
    public async Task Changed_drivers_are_refused()
    {
        var service = Create();
        Assert.True((await service.BackupDriversAsync()).Succeeded);
        var entry = service.ListBackups().Single();
        Assert.True((await service.RestoreDriversAsync(entry)).Succeeded);
        File.WriteAllText(Path.Combine(entry.Path, "extra.inf"), "[Version]");

        Assert.False((await service.RestoreDriversAsync(entry)).Succeeded);
        Assert.Equal(1, Imports);
    }

    [Fact]
    public async Task Without_administrator_rights_only_the_users_own_settings_are_saved()
    {
        _system.Elevated = false;
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            var change = TweakCatalog.All.SelectMany(t => t.Changes).First(c => !c.IsPattern && c.Hive == hive);
            _registry.Seed(change.Hive, change.KeyPath, change.ValueName, RegistryValueType.DWord, 1);
        }

        var service = Create();
        var result = await service.BackupRegistryAsync();

        Assert.True(result.Succeeded);
        Assert.Contains("Machine-wide", result.Message, StringComparison.Ordinal);
        Assert.All(_runner.Calls, c => Assert.StartsWith("HKCU", c.Args[1], StringComparison.Ordinal));
        Assert.True((await service.RestoreRegistryAsync(service.ListBackups().Single())).Succeeded);
    }

    [Theory]
    [InlineData("[HKEY_CURRENT_USER\\Software\\X]\r\n\"a\"=\"[HKEY_LOCAL_MACHINE]\"", true)]
    [InlineData("[HKEY_CURRENT_USER\\Software\\X]\r\n[HKEY_LOCAL_MACHINE\\Y]", false)]
    [InlineData("[HKEY_CURRENT_USER\\Software\\X]\r\n  [-HKLM\\Y]", false)]
    [InlineData("[HKEY_USERS\\S-1\\Y]", false)]
    [InlineData("[HKEY_CURRENT_USERS\\Y]", false)]
    public void User_settings_are_told_from_the_rest(string text, bool isUser)
        => Assert.Equal(isUser, RecoveryService.HoldsOnlyUserSettings(text));
}

/// <summary>Settings files that cannot be read, and two changes at once.</summary>
public sealed class KeptSettingsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeAppPaths _paths;
    private readonly string _file;

    public KeptSettingsTests()
    {
        _paths = new FakeAppPaths(_temp.Path);
        _paths.EnsureDirectoriesExist();
        _file = Path.Combine(_paths.ConfigurationDirectory, "performance.json");
    }

    public void Dispose() => _temp.Dispose();

    private PerformanceConfigStore Store() => new(_paths, NullLogger<PerformanceConfigStore>.Instance);

    private string[] Copies => Directory.GetFiles(_paths.ConfigurationDirectory, "performance.unreadable-*.json");

    private string WriteMine()
    {
        Store().Update(c => c.Profiles.Add(new PerformanceProfile { Id = "mine", Name = "Mine", Fan = new FanSetting { Mode = FanMode.Curve } }));
        return File.ReadAllText(_file);
    }

    [Fact]
    public void A_cut_off_file_is_kept_before_anything_is_written_over_it()
    {
        var half = WriteMine() is var text ? text[..(text.Length / 2)] : string.Empty;
        File.WriteAllText(_file, half);

        var store = Store();
        Assert.Null(store.Current.Find("mine"));
        store.Update(c => c.ApplyAtStart = false);

        Assert.Equal(half, File.ReadAllText(Assert.Single(Copies)));
        Assert.False(Store().Current.ApplyAtStart);
    }

    [Fact]
    public void An_unknown_word_costs_one_value_and_not_the_file()
    {
        var text = WriteMine();
        Assert.Contains("\"Curve\"", text, StringComparison.Ordinal);
        File.WriteAllText(_file, text.Replace("\"Curve\"", "\"SomethingNewer\"", StringComparison.Ordinal));

        var mine = Store().Current.Find("mine");

        Assert.NotNull(mine);
        Assert.Equal(default, mine.Fan.Mode);
        Assert.Empty(Copies);
    }

    [Fact]
    public void Only_the_newest_copies_stay()
    {
        for (var i = 0; i < 5; i++)
        {
            File.WriteAllText(_file, "{ broken " + i);
            _ = Store().Current;
            Thread.Sleep(5);
        }

        Assert.Equal(3, Copies.Length);
    }

    [Fact]
    public async Task Two_changes_at_once_are_both_kept()
    {
        using var settings = new JsonSettingsService(_paths, NullLogger<JsonSettingsService>.Instance, TimeProvider.System);
        await settings.LoadAsync();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => settings.UpdateAsync(s => s.PinnedPackageIds.Add("App" + i))));

        Assert.Equal(20, settings.Current.PinnedPackageIds.Count);
    }
}

public sealed class SturdyUpdateTests
{
    private readonly FakeWinGetClient _winget = new();
    private readonly FakeSettingsService _settings = new();
    private readonly GameSession _game = new();
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 13, 0, 0, TimeSpan.Zero));

    private sealed class GameSession : avgstef.Core.Gaming.IGameSessionState
    {
        public bool HoldBackgroundWork { get; set; }

        public bool IsGameRunning => HoldBackgroundWork;
    }

    private SoftwareQueueService Queue() => new(_winget, new InMemoryHistoryStore(), new RecordingActivityLog(), new RecordingNotificationService(), NullLogger<SoftwareQueueService>.Instance, _time);

    private UpdateCenterService Create() => new(_winget, new FakeWindowsUpdate(), _settings, Queue(),
        new LiveMonitorService(new FakePerformanceSource(), NullLogger<LiveMonitorService>.Instance),
        new RecordingNotificationService(), new RecordingActivityLog(), _time, NullLogger<UpdateCenterService>.Instance, _game);

    [Fact]
    public async Task Without_internet_the_check_says_so_and_waits()
    {
        _winget.ListError = new WinGetException("WinGet could not list updates.");
        var service = Create();

        await service.CheckSoftwareAsync();
        Assert.Contains("could not be checked", service.SoftwareError, StringComparison.Ordinal);

        _winget.Lists = 0;
        await service.TickAsync();
        Assert.Equal(0, _winget.Lists);
    }

    [Fact]
    public async Task Automatic_updates_stop_between_two_apps_when_a_game_starts()
    {
        _winget.Upgrades.Add(new WinGetPackage("A", "Pub.A", "1", "2", "winget"));
        _winget.Upgrades.Add(new WinGetPackage("B", "Pub.B", "1", "2", "winget"));
        var settings = _settings.Current;
        (settings.SoftwareUpdateMode, settings.MaintenanceWindowStartHour, settings.MaintenanceWindowEndHour) = (SoftwareUpdateMode.InstallInWindow, 12, 14);
        _settings.SetCurrent(settings);
        var service = Create();
        await service.CheckSoftwareAsync();
        _winget.OnOperation = () => _game.HoldBackgroundWork = true;

        await service.AutoInstallIfAllowedAsync(_time.GetLocalNow());

        Assert.Single(_winget.Operations);
        Assert.Null(_settings.Current.LastAutomaticUpdate);

        _game.HoldBackgroundWork = false;
        _winget.OnOperation = null;
        await service.AutoInstallIfAllowedAsync(_time.GetLocalNow());
        Assert.NotNull(_settings.Current.LastAutomaticUpdate);
    }

    [Fact]
    public async Task An_unexpected_error_ends_the_entry_and_the_next_one_runs()
    {
        var queue = Queue();
        _winget.OnOperation = () => throw new AggregateException("Not all processes in process tree could be terminated.");
        var first = queue.Enqueue(SoftwareOperationKind.Install, new WinGetPackage("A", "Pub.A", "1", null, "winget"));
        await queue.WhenIdle;
        _winget.OnOperation = null;

        Assert.Equal(QueueStatus.Failed, first.Status);
        var again = queue.Enqueue(SoftwareOperationKind.Install, first.Package);
        Assert.NotSame(first, again);
        await queue.WhenIdle;
        Assert.True(again.IsFinished);
    }
}

public sealed class ToolTextTests
{
    static ToolTextTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    [Theory]
    [InlineData(850, "Sí")]
    [InlineData(850, "Não")]
    [InlineData(866, "Да")]
    [InlineData(857, "Hayır")]
    [InlineData(932, "いいえ")]
    [InlineData(852, "Igen")]
    public void Answers_in_the_console_code_page_are_read(int codePage, string answer)
    {
        var console = Encoding.GetEncoding(codePage);
        var raw = Encoding.Latin1.GetString(console.GetBytes("useplatformtick   " + answer));

        Assert.EndsWith(answer, ToolText.Decode(raw, console), StringComparison.Ordinal);
    }

    [Fact]
    public void Utf8_is_read_as_utf8()
    {
        var raw = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("Árvíztűrő tükörfúrógép ✓"));

        Assert.Equal("Árvíztűrő tükörfúrógép ✓", ToolText.Decode(raw, Encoding.GetEncoding(852)));
    }
}

public sealed class SafeStartTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Only_an_avgstef_with_its_libraries_beside_it_may_start_with_full_rights()
    {
        var program = Path.Combine(_temp.Path, "avgstef.exe");
        Assert.False(ElevatedStartTask.KeepsLibraries(program));
        Assert.False(ElevatedStartTask.KeepsLibraries(null));

        File.WriteAllText(Path.Combine(_temp.Path, "avgstef_native.dll"), string.Empty);
        Assert.True(ElevatedStartTask.KeepsLibraries(program));
    }

    [Theory]
    [InlineData(600, 338)]
    [InlineData(1918, 1078)]
    [InlineData(1920, 1080)]
    [InlineData(2, 2)]
    public void Pictures_get_room_for_whole_blocks(int width, int height)
    {
        var (stride, size) = ClipPlayer.Memory(width, height);

        Assert.True(stride >= width * 4);
        Assert.Equal(0, stride % 64);
        Assert.True(size >= (stride * height) + 32);
    }
}
