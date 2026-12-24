using avgstef.Core.Optimization;
using avgstef.Modules.Optimization;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.Optimization;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

/// <summary>An in-memory system action runner: values keyed by action kind and target.</summary>
public sealed class FakeActionRunner : ISystemActionRunner
{
    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Missing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? FailTarget { get; set; }

    public List<string> Log { get; } = [];

    private static string Key(SystemAction a) => $"{a.Kind}:{a.Target}";

    public Task<SystemActionState> ReadAsync(SystemAction action, CancellationToken cancellationToken = default)
        => Task.FromResult(Missing.Contains(action.Target)
            ? SystemActionState.Missing
            : new SystemActionState(true, Values.TryGetValue(Key(action), out var v) ? v : null));

    public Task<string?> ApplyAsync(SystemAction action, CancellationToken cancellationToken = default)
    {
        Log.Add("apply " + action.Target);
        if (action.Target == FailTarget)
        {
            return Task.FromResult<string?>("refused (test)");
        }

        Values[Key(action)] = action.Kind == SystemActionKind.BootSetting && action.Value.Length == 0 ? null
            : action.DcValue is null ? action.Value : $"{action.Value}/{action.DcValue}";
        return Task.FromResult<string?>(null);
    }

    public Task<string?> RestoreAsync(SystemAction action, string? previous, CancellationToken cancellationToken = default)
    {
        Log.Add("restore " + action.Target);
        Values[Key(action)] = previous;
        return Task.FromResult<string?>(null);
    }
}

public class ExpertTweakTests
{
    private const string GpuClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    private static (TweakEngine Engine, FakeRegistry Registry, InMemoryBackupStore Backups, FakeActionRunner Actions) Create()
    {
        var registry = new FakeRegistry();
        var backups = new InMemoryBackupStore();
        var actions = new FakeActionRunner();
        var system = new FakeSystemInfoProvider { Elevated = true };
        return (new TweakEngine(registry, backups, system, NullLogger<TweakEngine>.Instance, TimeProvider.System, actions), registry, backups, actions);
    }

    [Fact]
    public void Every_expert_tweak_has_a_caution_is_manual_and_never_in_a_preset()
    {
        var experts = TweakCatalog.All.Where(t => t.HasCaution).ToList();
        Assert.True(experts.Count >= 40, $"only {experts.Count} expert tweaks");
        Assert.All(experts, t =>
        {
            Assert.Equal(TweakPreset.None, t.EffectivePresets);
            Assert.False(string.IsNullOrWhiteSpace(t.Caution));
            Assert.True(t.Changes.Count + t.SystemActions.Count > 0, t.Id);
        });
        foreach (var preset in new[] { TweakPreset.PowerSaver, TweakPreset.Balanced, TweakPreset.Gaming, TweakPreset.ExtremePerformance })
        {
            Assert.DoesNotContain(TweakCatalog.ForPreset(preset), t => t.HasCaution);
        }
    }

    [Fact]
    public void Ids_are_unique_and_actions_use_safe_arguments()
    {
        Assert.Equal(TweakCatalog.All.Count, TweakCatalog.All.Select(t => t.Id).Distinct().Count());
        foreach (var action in TweakCatalog.All.SelectMany(t => t.SystemActions))
        {
            switch (action.Kind)
            {
                case SystemActionKind.BootSetting:
                    Assert.True(WindowsSystemActionRunner.IsSafeToken(action.Target), action.Target);
                    Assert.True(action.Value.Length == 0 || WindowsSystemActionRunner.IsSafeToken(action.Value), action.Value);
                    break;
                case SystemActionKind.PowerSetting:
                    Assert.All(action.Target.Split(' '), p => Assert.True(WindowsSystemActionRunner.IsSafeToken(p), p));
                    break;
                case SystemActionKind.ScheduledTask:
                    Assert.StartsWith("\\", action.Target);
                    Assert.DoesNotContain('"', action.Target);
                    break;
                case SystemActionKind.PowerPlan:
                    Assert.True(Guid.TryParse(action.Target, out _));
                    Assert.True(Guid.TryParse(action.Value, out _));
                    break;
            }
        }
    }

    /// <summary>Found on a real Windows: one of the values was already there, Windows refused the next one, and the backup stayed.</summary>
    [Fact]
    public async Task A_refused_tweak_leaves_nothing_to_undo_even_when_a_part_of_it_was_there_before()
    {
        var (engine, registry, backups, _) = Create();
        var tweak = Two();
        registry.Seed(RegistryHive.LocalMachine, @"SOFTWARE\Trial\a", "Start", RegistryValueType.DWord, 0);
        registry.Seed(RegistryHive.LocalMachine, @"SOFTWARE\Trial\b", "Start", RegistryValueType.DWord, 1);
        registry.FailWrite = (key, _) => key.EndsWith('b');

        Assert.False((await engine.ApplyAsync(tweak)).Succeeded);

        Assert.Empty(await backups.GetTweakIdsWithBackupAsync());
    }

    /// <summary>Found on Windows 11: it lets a program make the key for the news feed, but not the value in it.</summary>
    [Fact]
    public async Task A_refused_tweak_leaves_no_empty_key_behind()
    {
        var (engine, registry, backups, _) = Create();
        registry.Seed(RegistryHive.LocalMachine, "SOFTWARE", "x", RegistryValueType.DWord, 0);
        registry.IgnoredValues.Add("Start");
        registry.FailAfterWrite = true;
        registry.FailDelete = true;

        Assert.False((await engine.ApplyAsync(Two())).Succeeded);

        Assert.False(registry.KeyExists(RegistryHive.LocalMachine, @"SOFTWARE\Trial"));
        Assert.Empty(await backups.GetTweakIdsWithBackupAsync());
    }

    /// <summary>Windows 11 protects the policy for News and interests, which only Windows 10 has.</summary>
    [Fact]
    public async Task A_tweak_for_older_windows_is_only_offered_there_but_can_always_be_undone()
    {
        var registry = new FakeRegistry();
        var backups = new InMemoryBackupStore();
        var news = TweakCatalog.All.Single(t => t.Id == "windows.news-feeds");
        TweakEngine On(int build) => new(registry, backups, new FakeSystemInfoProvider { Elevated = true, OperatingSystem = new("Windows", "Pro", "test", build, 1, "X64") }, NullLogger<TweakEngine>.Instance, TimeProvider.System, new FakeActionRunner());

        Assert.Equal(TweakState.Unsupported, (await On(26200).GetStatusAsync([news]))[0].State);
        Assert.False((await On(26200).ApplyAsync(news)).Succeeded);

        Assert.True((await On(19045).ApplyAsync(news)).Succeeded);
        Assert.Equal(TweakState.Applied, (await On(26200).GetStatusAsync([news]))[0].State);
        Assert.True((await On(26200).RevertAsync(news)).Succeeded);
    }

    /// <summary>An older avgstef left such a backup behind. Undo must not fail at a place that already holds the original.</summary>
    [Fact]
    public async Task Undo_does_not_write_what_is_already_as_before()
    {
        var (engine, registry, backups, _) = Create();
        var tweak = Two();
        foreach (var part in new[] { "a", "b" })
        {
            registry.Seed(RegistryHive.LocalMachine, $@"SOFTWARE\Trial\{part}", "Start", RegistryValueType.DWord, 1);
        }

        await backups.SaveAsync(tweak.Changes.Select(c => new TweakBackupEntry(tweak.Id, c.Hive, c.KeyPath, c.ValueName, true, RegistryValueType.DWord, "1", null, DateTimeOffset.Now)).ToList());
        registry.FailWrite = (_, _) => true;

        var result = await engine.RevertAsync(tweak);

        Assert.True(result.Succeeded, result.Message);
        Assert.Empty(await backups.GetTweakIdsWithBackupAsync());
    }

    private static TweakDefinition Two() => new("trial.two", "Two values", "Trial", "d", "b", "d", RiskLevel.Low, TweakLevel.Safe, TweakEffect.Immediate,
    [
        new(RegistryHive.LocalMachine, @"SOFTWARE\Trial\a", "Start", RegistryValueType.DWord, 0, "1"),
        new(RegistryHive.LocalMachine, @"SOFTWARE\Trial\b", "Start", RegistryValueType.DWord, 0, "1"),
    ]);

    /// <summary>Found on a real Windows without the SysMain service: compression was off before, and undo still wanted to turn it off.</summary>
    [Theory]
    [InlineData("False", 0)]
    [InlineData("True", 1)]
    public async Task Undo_of_a_memory_setting_runs_no_tool_when_nothing_has_to_change(string before, int calls)
    {
        var tools = new MemoryTools();
        var runner = new WindowsSystemActionRunner(tools, NullLogger<WindowsSystemActionRunner>.Instance);

        Assert.Null(await runner.RestoreAsync(new SystemAction(SystemActionKind.MemoryAgent, "MemoryCompression", "False", "True"), before));

        Assert.Equal(calls, tools.Scripts.Count(s => s.Contains("-MMAgent -MemoryCompression", StringComparison.Ordinal)));
    }

    private sealed class MemoryTools : avgstef.Core.Software.IProcessRunner
    {
        public List<string> Scripts { get; } = [];

        public Task<avgstef.Core.Software.ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            Scripts.Add(arguments[^1]);
            return Task.FromResult(new avgstef.Core.Software.ProcessResult(0, "MemoryAgent:MemoryCompression=False\nMemoryAgent:PageCombining=True\n", string.Empty));
        }
    }

    [Fact]
    public async Task Gpu_patterns_only_touch_the_matching_vendors_driver_key()
    {
        var (engine, registry, _, _) = Create();
        registry.Seed(RegistryHive.LocalMachine, $@"{GpuClass}\0000", "ProviderName", RegistryValueType.String, "Intel Corporation");
        registry.Seed(RegistryHive.LocalMachine, $@"{GpuClass}\0001", "ProviderName", RegistryValueType.String, "NVIDIA");
        var tweak = TweakCatalog.All.Single(t => t.Id == "gpu.nvidia-latency");

        var result = await engine.ApplyAsync(tweak);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(1, registry.Read(RegistryHive.LocalMachine, $@"{GpuClass}\0001", "LOWLATENCY").Value);
        Assert.False(registry.Read(RegistryHive.LocalMachine, $@"{GpuClass}\0000", "LOWLATENCY").ValueExists);

        Assert.True((await engine.RevertAsync(tweak)).Succeeded);
        Assert.False(registry.Read(RegistryHive.LocalMachine, $@"{GpuClass}\0001", "LOWLATENCY").ValueExists);
        Assert.Equal("NVIDIA", registry.Read(RegistryHive.LocalMachine, $@"{GpuClass}\0001", "ProviderName").Value);
    }

    [Fact]
    public async Task Gpu_tweaks_are_unavailable_without_that_vendors_card()
    {
        var (engine, registry, _, _) = Create();
        registry.Seed(RegistryHive.LocalMachine, $@"{GpuClass}\0000", "ProviderName", RegistryValueType.String, "NVIDIA");
        var amd = TweakCatalog.All.Single(t => t.Id == "gpu.amd-thermal-throttling") with { RetiredBecause = null };

        var status = Assert.Single(await engine.GetStatusAsync([amd]));
        Assert.Equal(TweakState.Unsupported, status.State);
        Assert.False((await engine.ApplyAsync(amd)).Succeeded);
        Assert.False(registry.Read(RegistryHive.LocalMachine, $@"{GpuClass}\0000", "PP_ThermalAutoThrottlingEnable").ValueExists);
    }

    [Fact]
    public async Task Nagle_tweak_is_written_to_every_network_interface()
    {
        var (engine, registry, _, _) = Create();
        const string Interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        registry.Seed(RegistryHive.LocalMachine, $@"{Interfaces}\{{aaa}}", "EnableDHCP", RegistryValueType.DWord, 1);
        registry.Seed(RegistryHive.LocalMachine, $@"{Interfaces}\{{bbb}}", "EnableDHCP", RegistryValueType.DWord, 1);
        var tweak = TweakCatalog.All.Single(t => t.Id == "net.nagle-off");

        Assert.True((await engine.ApplyAsync(tweak)).Succeeded);
        Assert.Equal(1, registry.Read(RegistryHive.LocalMachine, $@"{Interfaces}\{{aaa}}", "TCPNoDelay").Value);
        Assert.Equal(1, registry.Read(RegistryHive.LocalMachine, $@"{Interfaces}\{{bbb}}", "TCPNoDelay").Value);
        var status = Assert.Single(await engine.GetStatusAsync([tweak]));
        Assert.Equal(TweakState.Applied, status.State);
        Assert.Equal("1 (2 keys)", status.CurrentValues[0]);
    }

    [Fact]
    public async Task System_actions_are_backed_up_applied_verified_and_undone()
    {
        var (engine, _, backups, actions) = Create();
        var tweak = TweakCatalog.All.Single(t => t.Id == "boot.platform-timer");
        actions.Values["BootSetting:useplatformclock"] = "Yes";

        Assert.Equal(TweakState.NotApplied, Assert.Single(await engine.GetStatusAsync([tweak])).State);
        var result = await engine.ApplyAsync(tweak);

        Assert.True(result.Succeeded, result.Message);
        Assert.Null(actions.Values["BootSetting:useplatformclock"]);
        Assert.Equal("yes", actions.Values["BootSetting:useplatformtick"]);
        Assert.Equal(TweakState.Applied, Assert.Single(await engine.GetStatusAsync([tweak])).State);
        Assert.Equal(2, (await backups.GetAsync(tweak.Id)).Count);

        Assert.True((await engine.RevertAsync(tweak)).Succeeded);
        Assert.Equal("Yes", actions.Values["BootSetting:useplatformclock"]);
        Assert.Null(actions.Values["BootSetting:useplatformtick"]);
        Assert.Empty(await backups.GetAsync(tweak.Id));
    }

    [Fact]
    public async Task A_failing_action_puts_everything_back()
    {
        var (engine, registry, backups, actions) = Create();
        var tweak = TweakCatalog.All.Single(t => t.Id == "security.vbs") with { RetiredBecause = null };
        actions.FailTarget = "allowedinmemorysettings";

        var result = await engine.ApplyAsync(tweak);

        Assert.False(result.Succeeded);
        Assert.False(registry.Read(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard", "EnableVirtualizationBasedSecurity").ValueExists);
        Assert.Null(actions.Values["BootSetting:isolatedcontext"]);
        Assert.Contains("restore isolatedcontext", actions.Log);
        Assert.Empty(await backups.GetAsync(tweak.Id));
    }

    [Fact]
    public async Task Missing_scheduled_tasks_are_skipped()
    {
        var (engine, _, _, actions) = Create();
        var tweak = TweakCatalog.All.Single(t => t.Id == "tasks.family-safety");
        actions.Missing.Add(@"\Microsoft\Windows\Shell\FamilySafetyUpload");

        Assert.True((await engine.ApplyAsync(tweak)).Succeeded);
        Assert.DoesNotContain(@"apply \Microsoft\Windows\Shell\FamilySafetyUpload", actions.Log);
        Assert.Equal(TweakState.Applied, Assert.Single(await engine.GetStatusAsync([tweak])).State);
    }

    [Fact]
    public async Task Without_a_runner_action_tweaks_are_refused()
    {
        var engine = new TweakEngine(new FakeRegistry(), new InMemoryBackupStore(), new FakeSystemInfoProvider { Elevated = true }, NullLogger<TweakEngine>.Instance, TimeProvider.System);
        var result = await engine.ApplyAsync(TweakCatalog.All.Single(t => t.Id == "boot.dynamic-tick"));
        Assert.False(result.Succeeded);
    }

    [Theory]
    [InlineData("1", null, "1", true)]
    [InlineData("1", null, "1/0", true)]
    [InlineData("1", "1", "1/0", false)]
    [InlineData("1", "1", "1/1", true)]
    public void Power_setting_matching_respects_battery_values(string ac, string? dc, string current, bool expected)
        => Assert.Equal(expected, ISystemActionRunner.Matches(new SystemAction(SystemActionKind.PowerSetting, "SUB_PROCESSOR X", ac, "d", dc), current));

    [Fact]
    public void Boot_values_are_parsed_from_bcdedit_output()
    {
        const string Output = "Windows Boot Loader\r\n-------------------\r\nidentifier              {current}\r\ndisabledynamictick      Yes\r\nuseplatformtick         Yes\r\n";
        Assert.Equal("Yes", WindowsSystemActionRunner.ParseBootValue(Output, "disabledynamictick"));
        Assert.Equal("Yes", WindowsSystemActionRunner.ParseBootValue(Output, "useplatformtick"));
        Assert.Null(WindowsSystemActionRunner.ParseBootValue(Output, "useplatformclock"));
        Assert.Null(WindowsSystemActionRunner.ParseBootValue(Output, "disabledynamic"));
        Assert.Equal("Yes", WindowsSystemActionRunner.ParseBootValue("disabledynamictick      Igen", "disabledynamictick"));
        Assert.Equal("No", WindowsSystemActionRunner.ParseBootValue("isolatedcontext   Nein", "isolatedcontext"));
        Assert.Equal("0x15000075", WindowsSystemActionRunner.ParseBootValue("allowedinmemorysettings 0x15000075", "allowedinmemorysettings"));
    }

    [Fact]
    public void Power_indexes_are_the_last_two_hex_values_in_any_language()
    {
        const string Output = """
            Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)
              Subgroup GUID: 54533251-82be-4824-96c1-47b60b740d00  (Processor power management)
                Power Setting GUID: 893dee8e-2bef-41e0-89c6-b55d0929964c  (Minimum processor state)
                  Minimum Possible Setting: 0x00000000
                  Maximum Possible Setting: 0x00000064
                  Possible Settings increment: 0x00000001
                  Possible Settings units: %
                Aktueller Wechselstromindex: 0x00000064
                Aktueller Gleichstromindex: 0x00000005
            """;
        Assert.Equal("100/5", WindowsSystemActionRunner.ParsePowerIndexes(Output));
        Assert.Null(WindowsSystemActionRunner.ParsePowerIndexes("Invalid parameters"));
    }

    [Fact]
    public void Unsafe_tokens_are_refused()
    {
        Assert.True(WindowsSystemActionRunner.IsSafeToken("disabledynamictick"));
        Assert.True(WindowsSystemActionRunner.IsSafeToken("0x0"));
        Assert.False(WindowsSystemActionRunner.IsSafeToken("yes & del"));
        Assert.False(WindowsSystemActionRunner.IsSafeToken("a;b"));
        Assert.False(WindowsSystemActionRunner.IsSafeToken(string.Empty));
    }

    [Fact]
    public void PowerShell_key_values_are_parsed()
    {
        var values = WindowsSystemActionRunner.ParseKeyValues("MemoryAgent:MemoryCompression=True\r\nTcpSetting:CongestionProvider=CUBIC\r\nnoise\r\n");
        Assert.Equal("True", values["MemoryAgent:MemoryCompression"]);
        Assert.Equal("CUBIC", values["TcpSetting:CongestionProvider"]);
        Assert.Equal(2, values.Count);
    }

    [Fact]
    public void Expert_tools_have_cautions_where_they_change_the_system()
    {
        Assert.All(ExpertToolCatalog.All.Where(t => t.IsDestructive), t => Assert.True(t.HasCaution, t.Id));
        Assert.Equal(ExpertToolCatalog.All.Count, ExpertToolCatalog.All.Select(t => t.Id).Distinct().Count());
    }
}
