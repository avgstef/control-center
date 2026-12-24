using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Changes;
using avgstef.Core.Debloat;
using avgstef.Core.Gaming;
using avgstef.Core.Maintenance;
using avgstef.Core.Optimization;
using avgstef.Core.Results;
using avgstef.Modules.Changes;
using avgstef.Modules.Debloat;
using avgstef.Modules.Gaming;
using avgstef.Modules.Optimization;
using avgstef.Modules.Personalization;
using avgstef.UnitTests.App;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

/// <summary>One list of everything that was changed, and every way back.</summary>
public sealed class ChangeLedgerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeRegistry _registry = new();
    private readonly InMemoryBackupStore _backups = new();
    private readonly InMemoryRemovalStore _removals = new();
    private readonly FakeSystemInfoProvider _system = new() { Elevated = true };
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 21, 0, 0, TimeSpan.Zero));
    private readonly FakeStartup _startup = new();
    private readonly DemoDns _dns = new();
    private readonly RecordingNotificationService _notifications = new();
    private readonly FakeRunningProcesses _processes = new();
    private readonly FakeAppPaths _paths;
    private readonly TweakEngine _engine;
    private readonly PersonalizationService _look;
    private readonly GameBoostService _boost;

    public ChangeLedgerTests()
    {
        _paths = new FakeAppPaths(_temp.Path);
        _paths.EnsureDirectoriesExist();
        _engine = new TweakEngine(_registry, _backups, _system, NullLogger<TweakEngine>.Instance, _time);
        _look = new PersonalizationService(_registry, new FakeWallpaper(), new RecordingBroadcaster(), _system, _paths, _time, NullLogger<PersonalizationService>.Instance);
        var source = new FakePerformanceSource();
        var game = new GameInfo("custom:1", "Test game", GameLauncher.Custom, string.Empty, "/games/test.exe", null, null, null);
        _boost = new GameBoostService(new FakeLibraryScanner([game]), _processes, new FakePowerPlans(), _registry, _system, source,
            new LiveMonitorService(source, NullLogger<LiveMonitorService>.Instance), new GamingConfigStore(_paths, NullLogger<GamingConfigStore>.Instance),
            new GameSessionStore(_paths, NullLogger<GameSessionStore>.Instance), new BoostStateStore(_paths, NullLogger<BoostStateStore>.Instance), _notifications, new RecordingActivityLog(), _time, NullLogger<GameBoostService>.Instance);
        _boost.SetLibraryForTests([game]);
    }

    /// <summary>A simple tweak of the real catalog that only writes to the user's own settings.</summary>
    private static TweakDefinition Some(int index = 0)
        => TweakCatalog.Offered.Where(t => !t.RequiresAdministrator && t.SystemActions.Count == 0 && t.Changes.All(c => !c.KeyPath.Contains('*'))).ElementAt(index);

    public void Dispose()
    {
        _boost.Dispose();
        _temp.Dispose();
    }

    private ChangeLedger Create() => new(new ChangeHistoryStore(_paths, NullLogger<ChangeHistoryStore>.Instance), _engine, _backups,
        new DebloatService(new FakeAppxManager(), _removals, NullLogger<DebloatService>.Instance, _time), _look, _startup, _dns, _time);

    private TrialService Trials(ChangeLedger ledger) => new(ledger, _boost, _notifications, new RecordingActivityLog(), _time, NullLogger<TrialService>.Instance);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_unticked_in_Tune_stays_unticked_after_a_no(bool trial)
    {
        var confirm = new AutoConfirmation(false);
        var tweaks = new OptimizationViewModel(_engine, confirm, new FakeShellLauncher(), new Elevated(), new RecordingActivityLog(), _notifications,
            new ChangeSafetyService(new FakeRestorePoints(), new FakeSettingsService(), _system));
        var page = new TuneViewModel(tweaks, Create(), _time);
        await tweaks.LoadAsync();
        page.Level = 1;
        var unwanted = page.Tweaks.First(t => t.IsSelected);
        var chosen = tweaks.SelectedCount;
        unwanted.IsSelected = false;

        await (trial ? page.TryCommand : page.ApplyCommand).ExecuteAsync(null);

        Assert.Single(confirm.Titles);
        Assert.False(unwanted.IsSelected);
        Assert.Contains(unwanted, page.Tweaks);
        Assert.Equal(chosen - 1, tweaks.SelectedCount);
        Assert.Empty(await _backups.GetTweakIdsWithBackupAsync());
    }

    private sealed class Elevated : IElevationService
    {
        public bool IsElevated => true;

        public OperationResult RestartElevated() => OperationResult.Failure("Not in tests.");
    }

    [Fact]
    public async Task Changes_from_before_the_list_existed_are_in_it()
    {
        Assert.True((await _engine.ApplyAsync(Some())).Succeeded);
        await _removals.AddAsync(new AppRemovalRecord(0, _time.Now.AddDays(-3), "Contoso.App", "Contoso.App_1", "Contoso", null, false));

        var list = await Create().ReadAsync();

        Assert.Equal([ChangeKind.Tweak, ChangeKind.RemovedApp], list.Select(e => e.Kind));
        Assert.Equal(Some().Name, list[0].Name);
        Assert.All(list, e => Assert.True(e.IsActive));
    }

    [Fact]
    public async Task Putting_a_tweak_back_restores_the_value_and_keeps_the_history()
    {
        var tweak = Some();
        var change = tweak.Changes[0];
        var before = _registry.Read(change.Hive, change.KeyPath, change.ValueName);
        await _engine.ApplyAsync(tweak);
        var ledger = Create();
        var entry = (await ledger.ReadAsync())[0];

        var result = await ledger.UndoAsync(entry);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(before.ValueExists, _registry.Read(change.Hive, change.KeyPath, change.ValueName).ValueExists);
        var after = Assert.Single(await ledger.ReadAsync());
        Assert.False(after.IsActive);
    }

    [Fact]
    public async Task A_tweak_undone_on_its_own_page_is_undone_in_the_list_and_can_be_applied_again()
    {
        var ledger = Create();
        await _engine.ApplyAsync(Some());
        await ledger.ReadAsync();
        await _engine.RevertAsync(Some());
        Assert.False(Assert.Single(await ledger.ReadAsync()).IsActive);

        await _engine.ApplyAsync(Some());
        var list = await ledger.ReadAsync();
        Assert.Equal(2, list.Count);
        Assert.Single(list, e => e.IsActive);
    }

    [Fact]
    public async Task The_look_keeps_its_first_original_over_several_changes()
    {
        var ledger = Create();
        await _look.ApplyChoiceAsync("theme.apps", "dark");
        var entry = Assert.Single(await ledger.ReadAsync());
        Assert.Equal("light", entry.Before);

        var result = await ledger.UndoAsync(entry);

        Assert.True(result.Succeeded, result.Message);
        Assert.False(Assert.Single(await ledger.ReadAsync()).IsActive);
        Assert.Equal("light", _look.ReadCurrent(_look.Options.Single(o => o.Id == "theme.apps")));
    }

    [Fact]
    public async Task Changing_the_look_back_by_hand_closes_the_entry()
    {
        var ledger = Create();
        await _look.ApplyChoiceAsync("theme.apps", "dark");
        await _look.ApplyChoiceAsync("theme.apps", "light");
        Assert.False(Assert.Single(await ledger.ReadAsync()).IsActive);
    }

    [Fact]
    public async Task Startup_apps_and_dns_go_back_too()
    {
        var ledger = Create();
        var item = _startup.List()[0];
        _startup.SetEnabled(item, false);
        ledger.NoteStartup(item, false);
        var before = _dns.Read()!;
        await _dns.SetAsync("Ethernet", ["1.1.1.1", "1.0.0.1"], null);
        ledger.NoteDns(before, ["1.1.1.1", "1.0.0.1"]);

        var list = await ledger.ReadAsync();
        Assert.Equal("Was your router, now Cloudflare", list.Single(e => e.Kind == ChangeKind.Dns).Detail);
        foreach (var entry in list)
        {
            var result = await ledger.UndoAsync(entry);
            Assert.True(result.Succeeded, result.Message);
        }

        Assert.True(_startup.List()[0].IsEnabled);
        Assert.Empty(_dns.Read()!.V4);
        Assert.All(await ledger.ReadAsync(), e => Assert.False(e.IsActive));
    }

    [Fact]
    public async Task A_changed_file_cannot_make_avgstef_write_anything_else()
    {
        var store = new ChangeHistoryStore(_paths, NullLogger<ChangeHistoryStore>.Instance);
        store.Update(h => h.Entries.AddRange(
        [
            new ChangeEntry { Kind = ChangeKind.Tweak, Target = "evil.tweak", Name = "x", At = _time.Now },
            new ChangeEntry { Kind = ChangeKind.StartupApp, Target = @"MachineRun:C:\evil.exe", Name = "y", Before = "on", At = _time.Now },
            new ChangeEntry { Kind = ChangeKind.WindowsLook, Target = "theme.apps", Name = "z", Before = "& calc.exe", At = _time.Now },
            new ChangeEntry { Kind = ChangeKind.Dns, Target = "Ethernet", Name = "dns", Before = "1.1.1.1 & calc;8.8.8.8|", At = _time.Now },
        ]));
        var writes = 0;
        _registry.FailWrite = (_, _) => ++writes < 0;
        var ledger = Create();
        var entries = store.Current.Entries;

        Assert.False((await ledger.UndoAsync(entries.Single(e => e.Name == "x"))).Succeeded);
        Assert.False((await ledger.UndoAsync(entries.Single(e => e.Name == "y"))).Succeeded);
        await ledger.UndoAsync(entries.Single(e => e.Name == "z"));
        await ledger.UndoAsync(entries.Single(e => e.Name == "dns"));

        Assert.Equal(0, writes);
        Assert.Equal(["8.8.8.8"], _dns.Read()!.V4);
    }

    [Fact]
    public async Task A_trial_goes_back_by_itself_and_only_when_its_time_is_over()
    {
        var ledger = Create();
        await _engine.ApplyAsync(Some());
        await _engine.ApplyAsync(Some(1));
        Assert.Equal(1, await ledger.TryUntilAsync([Some().Id], Trial.EndFor(_time.Now)));
        var trials = Trials(ledger);

        await trials.CheckAsync();
        Assert.Equal(2, (await ledger.ReadAsync()).Count(e => e.IsActive));

        // avgstef was closed over night and starts again at noon.
        _time.Now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        await Trials(Create()).CheckAsync();

        var left = Assert.Single(await ledger.ReadAsync(), e => e.IsActive);
        Assert.Equal(Some(1).Id, left.Target);
        Assert.Contains(_notifications.Posted, n => n.Title == "Trial over");
    }

    [Fact]
    public async Task A_kept_trial_stays()
    {
        var ledger = Create();
        await _engine.ApplyAsync(Some());
        await ledger.TryUntilAsync([Some().Id], Trial.EndFor(_time.Now));
        ledger.Keep([(await ledger.ReadAsync())[0].Id]);
        _time.Now = _time.Now.AddDays(2);

        await Trials(ledger).CheckAsync();

        Assert.True((await ledger.ReadAsync())[0].IsActive);
    }

    [Fact]
    public async Task Nothing_goes_back_during_a_game_and_a_refusal_is_said_once()
    {
        var ledger = Create();
        await _engine.ApplyAsync(Some());
        await ledger.TryUntilAsync([Some().Id], _time.Now.AddMinutes(-1));
        _processes.Processes.Add(new RunningProcess(1, "test", "/games/test.exe"));
        await _boost.TickAsync();
        var trials = Trials(ledger);
        await trials.CheckAsync();
        Assert.True((await ledger.ReadAsync())[0].IsActive);

        _processes.Processes.Clear();
        await _boost.TickAsync();
        await _boost.TickAsync();
        _notifications.Posted.Clear();
        _registry.FailWrite = (_, _) => true;
        _registry.FailDelete = true;
        await trials.CheckAsync();
        await trials.CheckAsync();

        Assert.True((await ledger.ReadAsync())[0].IsActive);
        Assert.Single(_notifications.Posted);
    }

    [Theory]
    [InlineData(21, 25, 6)]
    [InlineData(23, 25, 6)]
    [InlineData(1, 24, 6)]
    [InlineData(3, 25, 6)]
    [InlineData(12, 25, 6)]
    public void A_trial_ends_in_the_morning_and_never_too_soon(int hour, int day, int end)
        => Assert.Equal(new DateTimeOffset(2026, 12, day, end, 0, 0, TimeSpan.Zero), Trial.EndFor(new DateTimeOffset(2026, 12, 24, hour, 0, 0, TimeSpan.Zero)));

    [Fact]
    public async Task The_page_groups_by_day_and_puts_a_whole_day_back()
    {
        var ledger = Create();
        await _engine.ApplyAsync(Some());
        _time.Now = _time.Now.AddDays(1);
        await _engine.ApplyAsync(Some(1));
        await _engine.ApplyAsync(Some(2));
        var confirm = new RecordingConfirmation();
        var page = new ChangesViewModel(ledger, Trials(ledger), confirm, _notifications, new RecordingActivityLog(), _time);
        await page.LoadAsync();

        Assert.Equal(["Today", "Yesterday"], page.Days.Select(d => d.Title));
        Assert.Equal("3 changes by avgstef are active", page.Headline);
        Assert.False(page.Days[1].CanUndo);

        confirm.Answer = false;
        await page.Days[0].UndoCommand.ExecuteAsync(null);
        Assert.Equal(3, page.ActiveCount);

        confirm.Answer = true;
        await page.Days[0].UndoCommand.ExecuteAsync(null);
        Assert.Equal(1, page.ActiveCount);
        Assert.Contains("today", confirm.LastTitle, StringComparison.Ordinal);
        Assert.Single(page.Days);
        var yesterday = page.Days[0];
        var row = yesterday.Items[0];
        page.ShowUndone = true;
        Assert.Equal(["Today", "Yesterday"], page.Days.Select(d => d.Title));

        // What did not change stays the same row, so that it can glide to its new place.
        Assert.Same(yesterday, page.Days[1]);
        Assert.Same(row, page.Days[1].Items[0]);
        page.ShowUndone = false;
        await page.LoadAsync();
        Assert.Same(yesterday, Assert.Single(page.Days));
        Assert.Same(row, yesterday.Items[0]);
    }

    private sealed class RecordingConfirmation : IConfirmationService
    {
        public bool Answer { get; set; } = true;

        public string LastTitle { get; private set; } = string.Empty;

        public Task<bool> ConfirmAsync(string title, string message, string confirmText = "Continue", bool isDestructive = false)
        {
            LastTitle = title;
            return Task.FromResult(Answer);
        }
    }

    private sealed class FakeStartup : IStartupManager
    {
        private StartupItem _item = new("Launcher", @"C:\launcher.exe", StartupLocation.UserRun, true, null, null);

        public IReadOnlyList<StartupItem> List() => [_item];

        public OperationResult SetEnabled(StartupItem item, bool enabled)
        {
            _item = _item with { IsEnabled = enabled };
            return OperationResult.Success("Done.");
        }
    }
}
