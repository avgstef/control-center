using avgstef.App.Services;
using avgstef.Core.Configuration;
using avgstef.Core.Optimization;
using avgstef.Core.Recovery;
using avgstef.Core.Results;
using avgstef.Core.Software;
using avgstef.Infrastructure.Configuration;
using avgstef.Modules.Optimization;
using avgstef.Modules.Recovery;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

public sealed class FakeRestorePoints : IRestorePointService
{
    public List<string> Created { get; } = [];

    public OperationResult NextResult { get; set; } = OperationResult.Success("Restore point created.");

    public Task<RestorePointStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new RestorePointStatus(true, "1 restore point(s) on this PC.", [new RestorePoint(1, "Test", DateTimeOffset.Now)]));

    public Task<OperationResult> CreateAsync(string description, CancellationToken cancellationToken = default)
    {
        Created.Add(description);
        return Task.FromResult(NextResult);
    }
}

/// <summary>Pretends to be reg.exe / pnputil.exe: records calls and creates the files the real tools would.</summary>
public sealed class ToolRunner : IProcessRunner
{
    public List<(string File, IReadOnlyList<string> Args)> Calls { get; } = [];

    public int ExitCode { get; set; }

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, Action<string>? onOutputLine, CancellationToken cancellationToken)
    {
        Calls.Add((fileName, arguments));
        if (ExitCode == 0 && fileName.EndsWith("reg.exe", StringComparison.OrdinalIgnoreCase) && arguments[0] == "export")
        {
            File.WriteAllText(arguments[2], $"Windows Registry Editor Version 5.00\r\n\r\n[{arguments[1].Replace("HKCU", "HKEY_CURRENT_USER", StringComparison.Ordinal)}]\r\n");
        }

        if (ExitCode == 0 && fileName.EndsWith("pnputil.exe", StringComparison.OrdinalIgnoreCase) && arguments[0] == "/export-driver")
        {
            var folder = Path.Combine(arguments[2], "oem1.inf_amd64");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "oem1.inf"), "[Version]");
        }

        return Task.FromResult(new ProcessResult(ExitCode, string.Empty, string.Empty));
    }
}

public sealed class RecoveryServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private (RecoveryService Service, FakeRegistry Registry, ToolRunner Runner, TweakEngine Engine, FakeSettingsService Settings, FakeSystemInfoProvider System) Create()
    {
        var registry = new FakeRegistry();
        var runner = new ToolRunner();
        var system = new FakeSystemInfoProvider();
        var settings = new FakeSettingsService();
        var engine = new TweakEngine(registry, new InMemoryBackupStore(), system, NullLogger<TweakEngine>.Instance, TimeProvider.System);
        var service = new RecoveryService(AppPaths.ForRoot(_temp.Path), runner, registry, engine, settings, new InMemoryRemovalStore(), system,
            NullLogger<RecoveryService>.Instance, TimeProvider.System);
        return (service, registry, runner, engine, settings, system);
    }

    [Fact]
    public async Task Registry_backup_exports_only_existing_managed_keys_and_is_listed()
    {
        var (service, registry, runner, _, _, _) = Create();
        // The fake registry also creates the parent keys, so pick a key that has no other managed key above it.
        var all = TweakCatalog.All.SelectMany(t => t.Changes).Where(c => !c.IsPattern).ToList();
        var change = all.First(c => c.Hive == RegistryHive.CurrentUser
            && !all.Any(o => o.Hive == c.Hive && c.KeyPath.StartsWith(o.KeyPath + "\\", StringComparison.OrdinalIgnoreCase)));
        registry.Seed(change.Hive, change.KeyPath, change.ValueName, RegistryValueType.DWord, 1);

        var result = await service.BackupRegistryAsync();

        Assert.True(result.Succeeded, result.Message);
        var call = Assert.Single(runner.Calls);
        Assert.Equal("export", call.Args[0]);
        Assert.Equal("HKCU\\" + change.KeyPath, call.Args[1]);
        var entry = Assert.Single(service.ListBackups());
        Assert.Equal(BackupKind.Registry, entry.Kind);
        Assert.Equal(1, entry.ItemCount);
    }

    [Fact]
    public async Task Registry_backup_with_nothing_to_export_fails_honestly()
    {
        var (service, _, _, _, _, _) = Create();
        var result = await service.BackupRegistryAsync();
        Assert.False(result.Succeeded);
        Assert.Empty(service.ListBackups());
    }

    [Fact]
    public async Task Driver_backup_needs_administrator_and_is_verified()
    {
        var (service, _, runner, _, _, system) = Create();

        system.Elevated = false;
        Assert.False((await service.BackupDriversAsync()).Succeeded);
        Assert.Empty(runner.Calls);

        system.Elevated = true;
        var result = await service.BackupDriversAsync();
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(BackupKind.Drivers, Assert.Single(service.ListBackups()).Kind);

        runner.ExitCode = 5;
        Assert.False((await service.BackupDriversAsync()).Succeeded);
        Assert.Single(service.ListBackups());
    }

    [Fact]
    public async Task Snapshot_restore_plans_and_reverses_tweaks_applied_since()
    {
        var (service, registry, _, engine, settings, _) = Create();
        await service.CreateSnapshotAsync();
        var snapshot = await service.LoadSnapshotAsync(service.ListBackups().Single().Path);

        var tweak = TweakCatalog.All.Single(t => t.Id == "explorer.show-extensions");
        Assert.True((await engine.ApplyAsync(tweak)).Succeeded);
        var changed = settings.Current;
        changed.Accent = AccentTheme.Cyan;
        await settings.SaveAsync(changed);

        var plan = await service.PlanRestoreAsync(snapshot);
        Assert.Contains(plan, a => a.Kind == SnapshotActionKind.UndoTweak && a.Tweak == tweak);
        Assert.Contains(plan, a => a.Kind == SnapshotActionKind.RestoreSettings);

        var result = await service.ExecuteRestoreAsync(snapshot, plan);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(TweakState.NotApplied, (await engine.GetStatusAsync([tweak]))[0].State);
        Assert.Equal(AccentTheme.Orange, settings.Current.Accent);
    }

    [Fact]
    public async Task Tweaks_changed_outside_avgstef_are_reported_not_forced()
    {
        var (service, registry, _, _, _, _) = Create();
        await service.CreateSnapshotAsync();
        var snapshot = await service.LoadSnapshotAsync(service.ListBackups().Single().Path);
        var change = TweakCatalog.All.Single(t => t.Id == "explorer.show-extensions").Changes[0];
        registry.Seed(change.Hive, change.KeyPath, change.ValueName, RegistryValueType.DWord, 0);

        var plan = await service.PlanRestoreAsync(snapshot);

        Assert.Contains(plan, a => a.Kind == SnapshotActionKind.CannotRestore);
        Assert.DoesNotContain(plan, a => a.Kind == SnapshotActionKind.UndoTweak);
    }

    [Fact]
    public void Only_backups_inside_the_backup_folder_can_be_deleted()
    {
        var (service, _, _, _, _, _) = Create();
        var outside = new BackupEntry(BackupKind.Snapshot, Path.Combine(_temp.Path, "elsewhere.json"), DateTimeOffset.Now, 1, 1);
        File.WriteAllText(outside.Path, "{}");

        Assert.False(service.Delete(outside).Succeeded);
        Assert.True(File.Exists(outside.Path));
    }
}

public class ChangeSafetyTests
{
    [Fact]
    public async Task Restore_point_is_created_only_when_enabled_and_elevated()
    {
        var points = new FakeRestorePoints();
        var settings = new FakeSettingsService();
        var system = new FakeSystemInfoProvider { Elevated = true };
        var safety = new ChangeSafetyService(points, settings, system);

        Assert.Equal("Restore point created.", await safety.BeforeChangeAsync("x"));
        Assert.Single(points.Created);

        system.Elevated = false;
        Assert.Contains("administrator", await safety.BeforeChangeAsync("x"), StringComparison.Ordinal);
        Assert.Single(points.Created);

        settings.SetCurrent(new AppSettings { CreateRestorePointBeforeChanges = false });
        system.Elevated = true;
        Assert.Null(await safety.BeforeChangeAsync("x"));
        Assert.Single(points.Created);
    }

    [Fact]
    public async Task Skipped_restore_point_is_reported_as_such()
    {
        var points = new FakeRestorePoints { NextResult = OperationResult.Failure("Windows did not create a new restore point. By default it creates at most one every 24 hours.") };
        var safety = new ChangeSafetyService(points, new FakeSettingsService(), new FakeSystemInfoProvider { Elevated = true });
        Assert.Contains("24 hours", await safety.BeforeChangeAsync("x"), StringComparison.Ordinal);
    }
}
