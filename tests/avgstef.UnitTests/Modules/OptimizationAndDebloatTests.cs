using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Debloat;
using avgstef.Core.Optimization;
using avgstef.Core.Results;
using avgstef.Core.Software;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Persistence;
using avgstef.Modules.Debloat;
using avgstef.Modules.Optimization;
using avgstef.UnitTests.App;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.Software;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

/// <summary>An in-memory registry with optional failure injection.</summary>
public sealed class FakeRegistry : IRegistryAccess
{
    private readonly Dictionary<string, Dictionary<string, (RegistryValueType Type, object Value)>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public Func<string, string, bool>? FailWrite { get; set; }

    /// <summary>Simulates a policy that silently ignores writes to a value.</summary>
    public HashSet<string> IgnoredValues { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Simulates a protected place: the key is made, then the value is refused.</summary>
    public bool FailAfterWrite { get; set; }

    private static string Key(RegistryHive hive, string path) => $"{hive}\\{path.Trim('\\')}";

    public void Seed(RegistryHive hive, string path, string name, RegistryValueType type, object value)
    {
        EnsureKey(hive, path)[name] = (type, value);
    }

    public bool KeyExists(RegistryHive hive, string path) => _keys.ContainsKey(Key(hive, path));

    public RegistryReadResult Read(RegistryHive hive, string keyPath, string valueName)
    {
        if (!_keys.TryGetValue(Key(hive, keyPath), out var values))
        {
            return new RegistryReadResult(false, false, null, null);
        }

        return values.TryGetValue(valueName, out var v)
            ? new RegistryReadResult(true, true, v.Type, v.Value)
            : new RegistryReadResult(true, false, null, null);
    }

    public string? FindTopmostMissingKey(RegistryHive hive, string keyPath)
    {
        var parts = keyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var depth = 1; depth <= parts.Length; depth++)
        {
            var path = string.Join('\\', parts.Take(depth));
            if (!_keys.ContainsKey(Key(hive, path)))
            {
                return path;
            }
        }

        return null;
    }

    public void Write(RegistryHive hive, string keyPath, string valueName, RegistryValueType type, object value)
    {
        if (FailWrite?.Invoke(keyPath, valueName) == true)
        {
            throw new UnauthorizedAccessException("Access denied (test).");
        }

        var values = EnsureKey(hive, keyPath);
        if (!IgnoredValues.Contains(valueName))
        {
            values[valueName] = (type, value);
        }

        if (FailAfterWrite)
        {
            throw new UnauthorizedAccessException("Access denied (test).");
        }
    }

    public bool FailDelete { get; set; }

    public void DeleteValue(RegistryHive hive, string keyPath, string valueName)
    {
        if (FailDelete)
        {
            throw new UnauthorizedAccessException("Access denied (test).");
        }

        if (_keys.TryGetValue(Key(hive, keyPath), out var values))
        {
            values.Remove(valueName);
        }
    }

    public void DeleteEmptyKeys(RegistryHive hive, string keyPath, string topmost)
    {
        for (var path = keyPath; path.StartsWith(topmost, StringComparison.OrdinalIgnoreCase); path = path[..path.LastIndexOf('\\')])
        {
            if ((_keys.TryGetValue(Key(hive, path), out var values) && values.Count > 0) || GetSubKeyNames(hive, path).Count > 0)
            {
                return;
            }

            _keys.Remove(Key(hive, path));
            if (path.Length == topmost.Length)
            {
                return;
            }
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string keyPath)
    {
        var prefix = Key(hive, keyPath) + "\\";
        return _keys.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[prefix.Length..].Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private Dictionary<string, (RegistryValueType, object)> EnsureKey(RegistryHive hive, string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        Dictionary<string, (RegistryValueType, object)>? last = null;
        for (var depth = 1; depth <= parts.Length; depth++)
        {
            var key = Key(hive, string.Join('\\', parts.Take(depth)));
            if (!_keys.TryGetValue(key, out last))
            {
                _keys[key] = last = new Dictionary<string, (RegistryValueType, object)>(StringComparer.OrdinalIgnoreCase);
            }
        }

        return last!;
    }
}

public sealed class InMemoryBackupStore : ITweakBackupStore
{
    private readonly List<TweakBackupEntry> _entries = [];

    public Task SaveAsync(IReadOnlyList<TweakBackupEntry> entries, CancellationToken cancellationToken = default)
    {
        _entries.AddRange(entries);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TweakBackupEntry>> GetAsync(string tweakId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TweakBackupEntry>>(_entries.Where(e => e.TweakId == tweakId).ToList());

    public Task<IReadOnlyCollection<string>> GetTweakIdsWithBackupAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyCollection<string>>(_entries.Select(e => e.TweakId).ToHashSet());

    public Task DeleteAsync(string tweakId, CancellationToken cancellationToken = default)
    {
        _entries.RemoveAll(e => e.TweakId == tweakId);
        return Task.CompletedTask;
    }
}

public class TweakCatalogTests
{
    [Fact]
    public void Every_tweak_is_documented_and_unique()
    {
        Assert.Equal(TweakCatalog.All.Count, TweakCatalog.All.Select(t => t.Id).Distinct().Count());
        Assert.All(TweakCatalog.All, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
            Assert.False(string.IsNullOrWhiteSpace(t.Benefit));
            Assert.False(string.IsNullOrWhiteSpace(t.Drawbacks));
            Assert.True(t.Changes.Count + t.SystemActions.Count > 0, t.Id);
        });
        Assert.All(Enum.GetValues<TweakLevel>(), level => Assert.Contains(TweakCatalog.All, t => t.Level == level));
    }

    [Fact]
    public void Security_components_are_never_touched_outside_expert_tweaks()
    {
        string[] forbidden = ["Windows Defender", "WindowsUpdate", "Windows Update", "Firewall", "EnableLUA", "SecurityHealth", "wuauserv"];
        Assert.All(TweakCatalog.All.Where(t => !t.HasCaution).SelectMany(t => t.Changes), c =>
            Assert.DoesNotContain(forbidden, f => c.KeyPath.Contains(f, StringComparison.OrdinalIgnoreCase) || c.ValueName.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Presets_build_on_each_other()
    {
        var saver = TweakCatalog.ForPreset(TweakPreset.PowerSaver).ToList();
        var balanced = TweakCatalog.ForPreset(TweakPreset.Balanced).ToList();
        var gaming = TweakCatalog.ForPreset(TweakPreset.Gaming).ToList();
        var extreme = TweakCatalog.ForPreset(TweakPreset.ExtremePerformance).ToList();
        Assert.True(balanced.Count < gaming.Count && gaming.Count < extreme.Count);
        Assert.All(balanced, t => Assert.Contains(t, extreme));
        Assert.DoesNotContain(saver, t => t.Id == "power.throttling-off");
        Assert.All(TweakCatalog.All.Where(t => t.ManualOnly), t => Assert.Equal(TweakPreset.None, t.EffectivePresets));
        Assert.All(TweakCatalog.All.Where(t => t.Risk == RiskLevel.High), t => Assert.True(t.ManualOnly, t.Id));
    }

    [Fact]
    public void Every_category_has_tweaks_and_service_changes_never_create_keys()
    {
        Assert.True(TweakCatalog.All.Count >= 50);
        Assert.All(TweakCatalog.All.SelectMany(t => t.Changes).Where(c => c.KeyPath.StartsWith(@"SYSTEM\CurrentControlSet\Services\", StringComparison.Ordinal) && c.ValueName == "Start"),
            c => Assert.True(c.RequiresKey, c.KeyPath));
    }

    [Fact]
    public void Security_weakening_values_are_only_in_expert_tweaks()
    {
        string[] sensitive = ["EnableVirtualizationBasedSecurity", "HVCIMATRequired", "EnableCfg", "KernelSEHOPEnabled", "MoveImages",
            "FeatureSettingsOverride", "DisableExceptionChainValidation", "SmartScreen", "Image File Execution Options", "MaintenanceDisabled", "DisableTsx",
            "NoAutoUpdate", "PP_ThermalAutoThrottlingEnable"];
        var touching = TweakCatalog.All.Where(t => t.Changes.Any(c => sensitive.Any(f =>
            c.KeyPath.Contains(f, StringComparison.OrdinalIgnoreCase) || c.ValueName.Contains(f, StringComparison.OrdinalIgnoreCase)))).ToList();
        Assert.NotEmpty(touching);
        Assert.All(touching, t =>
        {
            Assert.True(t.HasCaution, t.Id);
            Assert.Equal(TweakPreset.None, t.EffectivePresets);
            Assert.Equal(RiskLevel.High, t.Risk);
        });
    }

    [Fact]
    public void Defender_and_firewall_are_never_turned_off()
    {
        string[] forbidden = ["WinDefend", "MpsSvc", "EnableLUA", "DisableAntiSpyware", "DisableRealtimeMonitoring", @"Windows Defender", "EnableFirewall", "WdFilter", "SecurityHealthService"];
        Assert.All(TweakCatalog.All.SelectMany(t => t.Changes), c =>
            Assert.DoesNotContain(forbidden, f => c.KeyPath.Contains(f, StringComparison.OrdinalIgnoreCase) || c.ValueName.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Presets_are_cumulative()
    {
        Assert.True(TweakCatalog.ForLevel(TweakLevel.Safe).Count() < TweakCatalog.ForLevel(TweakLevel.Balanced).Count());
        Assert.Equal(TweakCatalog.All.Count, TweakCatalog.ForLevel(TweakLevel.Aggressive).Count());
    }
}

public class TweakEngineTests
{
    private static readonly TweakDefinition Extensions = TweakCatalog.All.Single(t => t.Id == "explorer.show-extensions");
    private static readonly TweakDefinition ContextMenu = TweakCatalog.All.Single(t => t.Id == "explorer.classic-context-menu");
    private static readonly TweakDefinition MultiValue = TweakCatalog.All.Single(t => t.Id == "suggestions.settings");
    private static readonly TweakDefinition MachineWide = TweakCatalog.All.Single(t => t.Id == "power.fast-startup");

    private static (TweakEngine Engine, FakeRegistry Registry, InMemoryBackupStore Backups, FakeSystemInfoProvider System) Create()
    {
        var registry = new FakeRegistry();
        var backups = new InMemoryBackupStore();
        var system = new FakeSystemInfoProvider();
        return (new TweakEngine(registry, backups, system, NullLogger<TweakEngine>.Instance, TimeProvider.System), registry, backups, system);
    }

    [Fact]
    public async Task Apply_saves_original_writes_and_verifies_then_undo_restores_it()
    {
        var (engine, registry, backups, _) = Create();
        var change = Extensions.Changes[0];
        registry.Seed(change.Hive, change.KeyPath, change.ValueName, RegistryValueType.DWord, 1);

        var applied = await engine.ApplyAsync(Extensions);
        Assert.True(applied.Succeeded, applied.Message);
        Assert.Equal(0, registry.Read(change.Hive, change.KeyPath, change.ValueName).Value);
        Assert.NotEmpty(await backups.GetAsync(Extensions.Id));
        Assert.Equal(TweakState.Applied, (await engine.GetStatusAsync([Extensions]))[0].State);

        var reverted = await engine.RevertAsync(Extensions);
        Assert.True(reverted.Succeeded, reverted.Message);
        Assert.Equal(1, registry.Read(change.Hive, change.KeyPath, change.ValueName).Value);
        Assert.Empty(await backups.GetAsync(Extensions.Id));
    }

    [Fact]
    public async Task Undo_deletes_values_and_keys_that_did_not_exist_before()
    {
        var (engine, registry, _, _) = Create();
        registry.Seed(RegistryHive.CurrentUser, @"Software\Classes", "x", RegistryValueType.DWord, 1);

        Assert.True((await engine.ApplyAsync(ContextMenu)).Succeeded);
        Assert.True(registry.KeyExists(RegistryHive.CurrentUser, ContextMenu.Changes[0].KeyPath));

        Assert.True((await engine.RevertAsync(ContextMenu)).Succeeded);
        Assert.False(registry.KeyExists(RegistryHive.CurrentUser, @"Software\Classes\CLSID"));
        Assert.True(registry.KeyExists(RegistryHive.CurrentUser, @"Software\Classes"));
    }

    [Fact]
    public async Task Reapplying_keeps_the_first_original_values()
    {
        var (engine, registry, _, _) = Create();
        var change = Extensions.Changes[0];
        registry.Seed(change.Hive, change.KeyPath, change.ValueName, RegistryValueType.DWord, 1);

        await engine.ApplyAsync(Extensions);
        await engine.ApplyAsync(Extensions);
        await engine.RevertAsync(Extensions);

        Assert.Equal(1, registry.Read(change.Hive, change.KeyPath, change.ValueName).Value);
    }

    [Fact]
    public async Task Failure_part_way_restores_what_was_already_written()
    {
        var (engine, registry, backups, _) = Create();
        foreach (var c in MultiValue.Changes)
        {
            registry.Seed(c.Hive, c.KeyPath, c.ValueName, RegistryValueType.DWord, 1);
        }

        registry.FailWrite = (_, name) => name == MultiValue.Changes[2].ValueName;

        var result = await engine.ApplyAsync(MultiValue);

        Assert.False(result.Succeeded);
        Assert.All(MultiValue.Changes, c => Assert.Equal(1, registry.Read(c.Hive, c.KeyPath, c.ValueName).Value));
        Assert.Empty(await backups.GetAsync(MultiValue.Id));
    }

    [Fact]
    public async Task Ignored_write_is_reported_as_not_applied()
    {
        var (engine, registry, _, _) = Create();
        registry.IgnoredValues.Add(Extensions.Changes[0].ValueName);

        var result = await engine.ApplyAsync(Extensions);

        Assert.False(result.Succeeded);
        Assert.Contains("did not stick", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Machine_wide_tweaks_need_administrator_and_never_elevate()
    {
        var (engine, registry, _, system) = Create();
        system.Elevated = false;

        var result = await engine.ApplyAsync(MachineWide);

        Assert.False(result.Succeeded);
        Assert.Contains("administrator", result.Message, StringComparison.Ordinal);
        Assert.False(registry.KeyExists(RegistryHive.LocalMachine, MachineWide.Changes[0].KeyPath));
    }

    [Fact]
    public async Task Windows_11_only_tweak_is_unsupported_on_Windows_10()
    {
        var (engine, _, _, system) = Create();
        system.OperatingSystem = system.OperatingSystem with { BuildNumber = 19045 };

        Assert.Equal(TweakState.Unsupported, (await engine.GetStatusAsync([ContextMenu]))[0].State);
        Assert.False((await engine.ApplyAsync(ContextMenu)).Succeeded);
    }

    [Fact]
    public async Task Undo_without_backup_is_refused()
    {
        var (engine, _, _, _) = Create();
        var result = await engine.RevertAsync(Extensions);
        Assert.False(result.Succeeded);
        Assert.Contains("no saved original", result.Message, StringComparison.Ordinal);
    }
}

public sealed class FakeAppxManager : IAppxManager
{
    public List<AppxPackageInfo> Installed { get; } = [];

    public HashSet<string> FailRemoval { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> RegisteredManifests { get; } = [];

    public Func<string, AppxPackageInfo?>? OnRegister { get; set; }

    public static AppxPackageInfo Package(string name, string? location = null, bool framework = false, bool nonRemovable = false, params string[] dependencies)
        => new(name, $"{name}_1.0.0.0_x64__8wekyb3d8bbwe", "CN=Microsoft", "1.0.0.0", location, framework, nonRemovable, "Store", dependencies);

    public Task<IReadOnlyList<AppxPackageInfo>> GetInstalledAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AppxPackageInfo>>(Installed.ToList());

    public Task<ProcessResult> RemoveAsync(string packageFullName, CancellationToken cancellationToken = default)
    {
        if (FailRemoval.Contains(packageFullName))
        {
            return Task.FromResult(new ProcessResult(1, string.Empty, "Remove-AppxPackage : Deployment failed (test)."));
        }

        Installed.RemoveAll(p => p.FullName == packageFullName);
        return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty));
    }

    public Task<ProcessResult> RegisterAsync(string manifestPath, CancellationToken cancellationToken = default)
    {
        RegisteredManifests.Add(manifestPath);
        if (OnRegister?.Invoke(manifestPath) is { } restored)
        {
            Installed.Add(restored);
        }

        return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty));
    }
}

public sealed class InMemoryRemovalStore : IAppRemovalStore
{
    public List<AppRemovalRecord> Records { get; } = [];

    public Task<long> AddAsync(AppRemovalRecord record, CancellationToken cancellationToken = default)
    {
        var id = Records.Count + 1L;
        Records.Add(record with { Id = id });
        return Task.FromResult(id);
    }

    public Task<IReadOnlyList<AppRemovalRecord>> GetRemovedAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<AppRemovalRecord>>(Records.Where(r => !r.Restored).Reverse().ToList());

    public Task MarkRestoredAsync(long id, CancellationToken cancellationToken = default)
    {
        var index = Records.FindIndex(r => r.Id == id);
        Records[index] = Records[index] with { Restored = true };
        return Task.CompletedTask;
    }
}

public class DebloatTests
{
    [Fact]
    public void Store_defender_winget_frameworks_and_dependencies_are_protected()
    {
        var weather = FakeAppxManager.Package("Microsoft.BingWeather");
        var dependedOn = FakeAppxManager.Package("Contoso.SharedLib");
        var consumer = FakeAppxManager.Package("Contoso.App", null, false, false, dependedOn.FullName);
        var packages = new[]
        {
            weather,
            FakeAppxManager.Package("Microsoft.WindowsStore"),
            FakeAppxManager.Package("Microsoft.SecHealthUI"),
            FakeAppxManager.Package("Microsoft.DesktopAppInstaller"),
            FakeAppxManager.Package("Microsoft.VCLibs.140.00", framework: true),
            FakeAppxManager.Package("Contoso.System", nonRemovable: true),
            dependedOn,
            consumer,
        };

        var candidates = DebloatService.Analyze(packages);

        Assert.True(candidates.Single(c => c.Package.Name == "Microsoft.BingWeather").IsRecommended);
        Assert.True(candidates.Single(c => c.Package.Name == "Microsoft.WindowsStore").IsProtected);
        Assert.True(candidates.Single(c => c.Package.Name == "Microsoft.SecHealthUI").IsProtected);
        Assert.True(candidates.Single(c => c.Package.Name == "Microsoft.DesktopAppInstaller").IsProtected);
        Assert.True(candidates.Single(c => c.Package.Name == "Contoso.System").IsProtected);
        Assert.Contains("Contoso.App", candidates.Single(c => c.Package.Name == "Contoso.SharedLib").ProtectionReason, StringComparison.Ordinal);
        Assert.DoesNotContain(candidates, c => c.Package.Name.StartsWith("Microsoft.VCLibs", StringComparison.Ordinal));
        Assert.False(candidates.Single(c => c.Package.Name == "Contoso.App").IsProtected);
    }

    [Fact]
    public void Explicit_recommendations_win_over_broad_windows_patterns()
    {
        var candidates = DebloatService.Analyze([FakeAppxManager.Package("Microsoft.Windows.Photos"), FakeAppxManager.Package("Microsoft.Windows.ShellExperienceHost")]);
        Assert.True(candidates.Single(c => c.Package.Name == "Microsoft.Windows.Photos").IsRecommended);
        Assert.True(candidates.Single(c => c.Package.Name == "Microsoft.Windows.ShellExperienceHost").IsProtected);
    }

    [Fact]
    public void Presets_select_by_level()
    {
        var candidates = DebloatService.Analyze([
            FakeAppxManager.Package("Microsoft.BingNews"),
            FakeAppxManager.Package("Microsoft.WindowsMaps"),
            FakeAppxManager.Package("Microsoft.ZuneMusic"),
        ]);

        Assert.Single(DebloatService.ForPreset(candidates, BloatLevel.Minimal));
        Assert.Equal(2, DebloatService.ForPreset(candidates, BloatLevel.Balanced).Count());
        Assert.Equal(3, DebloatService.ForPreset(candidates, BloatLevel.Aggressive).Count());
    }

    [Fact]
    public async Task Removal_is_verified_and_recorded_and_protected_apps_are_refused()
    {
        var appx = new FakeAppxManager();
        appx.Installed.Add(FakeAppxManager.Package("Microsoft.BingNews", @"C:\Program Files\WindowsApps\News"));
        appx.Installed.Add(FakeAppxManager.Package("Microsoft.WindowsStore"));
        var store = new InMemoryRemovalStore();
        var service = new DebloatService(appx, store, NullLogger<DebloatService>.Instance, TimeProvider.System);
        var candidates = await service.AnalyzeAsync();

        var news = await service.RemoveAsync(candidates.Single(c => c.Package.Name == "Microsoft.BingNews"));
        var storeApp = await service.RemoveAsync(candidates.Single(c => c.Package.Name == "Microsoft.WindowsStore"));

        Assert.True(news.Succeeded);
        Assert.Equal("Microsoft News", Assert.Single(store.Records).DisplayName);
        Assert.False(storeApp.Succeeded);
        Assert.Contains(appx.Installed, p => p.Name == "Microsoft.WindowsStore");
    }

    [Fact]
    public async Task Failed_removal_reports_the_powershell_error()
    {
        var appx = new FakeAppxManager();
        var news = FakeAppxManager.Package("Microsoft.BingNews");
        appx.Installed.Add(news);
        appx.FailRemoval.Add(news.FullName);
        var service = new DebloatService(appx, new InMemoryRemovalStore(), NullLogger<DebloatService>.Instance, TimeProvider.System);

        var result = await service.RemoveAsync((await service.AnalyzeAsync())[0]);

        Assert.False(result.Succeeded);
        Assert.Contains("Deployment failed", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_reregisters_when_files_remain_and_otherwise_points_to_the_store()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(Path.Combine(temp.Path, "AppxManifest.xml"), "<Package />");
        var appx = new FakeAppxManager { OnRegister = _ => FakeAppxManager.Package("Microsoft.BingNews") };
        var store = new InMemoryRemovalStore();
        var service = new DebloatService(appx, store, NullLogger<DebloatService>.Instance, TimeProvider.System);
        var id = await store.AddAsync(new AppRemovalRecord(0, DateTimeOffset.Now, "Microsoft.BingNews", "x", "Microsoft News", temp.Path, false));
        var missingId = await store.AddAsync(new AppRemovalRecord(0, DateTimeOffset.Now, "Microsoft.GetHelp", "y", "Get Help", @"C:\does\not\exist", false));

        var restored = await service.RestoreAsync(store.Records.Single(r => r.Id == id));
        var missing = await service.RestoreAsync(store.Records.Single(r => r.Id == missingId));

        Assert.True(restored.Succeeded, restored.Message);
        Assert.True(store.Records.Single(r => r.Id == id).Restored);
        Assert.False(missing.Succeeded);
        Assert.Contains("Microsoft Store", missing.Message, StringComparison.Ordinal);
    }
}

public class AppxParsingTests
{
    [Fact]
    public void Parses_powershell_json_and_ignores_leading_noise()
    {
        const string json = "WARNING: something\r\n[{\"Name\":\"Microsoft.BingNews\",\"FullName\":\"Microsoft.BingNews_4.1_x64__8wekyb3d8bbwe\",\"Publisher\":\"CN=Microsoft\",\"Version\":\"4.1\",\"InstallLocation\":\"C:\\\\Program Files\\\\WindowsApps\\\\News\",\"IsFramework\":false,\"NonRemovable\":false,\"SignatureKind\":\"Store\",\"Dependencies\":[\"Microsoft.VCLibs.140.00_14.0_x64__8wekyb3d8bbwe\"]}]";

        var package = Assert.Single(PowerShellAppxManager.ParsePackages(json));

        Assert.Equal("Microsoft.BingNews", package.Name);
        Assert.Equal(@"C:\Program Files\WindowsApps\News", package.InstallLocation);
        Assert.Single(package.Dependencies);
    }

    [Fact]
    public void Quoting_escapes_single_quotes()
        => Assert.Equal("'C:\\it''s\\AppxManifest.xml'", PowerShellAppxManager.Quote("C:\\it's\\AppxManifest.xml"));

    [Fact]
    public async Task Invalid_package_names_are_rejected_before_running_anything()
    {
        var manager = new PowerShellAppxManager(new ThrowingRunner(), NullLogger<PowerShellAppxManager>.Instance);
        await Assert.ThrowsAsync<ArgumentException>(() => manager.RemoveAsync("x'; Remove-Item C:\\ -Recurse; '"));
    }

    private sealed class ThrowingRunner : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, Action<string>? onOutputLine, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Must not run.");
    }
}

public sealed class ChangeJournalTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Tweak_backups_and_app_removals_round_trip()
    {
        using var journal = new SqliteChangeJournal(AppPaths.ForRoot(_temp.Path), NullLogger<SqliteChangeJournal>.Instance);

        await journal.SaveAsync([new TweakBackupEntry("t1", RegistryHive.CurrentUser, @"Software\X", "V", true, RegistryValueType.DWord, "1", null, DateTimeOffset.Now)]);
        var backup = Assert.Single(await journal.GetAsync("t1"));
        Assert.Equal(RegistryValueType.DWord, backup.Type);
        Assert.Contains("t1", await journal.GetTweakIdsWithBackupAsync());
        await journal.DeleteAsync("t1");
        Assert.Empty(await journal.GetAsync("t1"));

        var id = await journal.AddAsync(new AppRemovalRecord(0, DateTimeOffset.Now, "A", "A_1", "App A", null, false));
        Assert.Single(await journal.GetRemovedAsync());
        await journal.MarkRestoredAsync(id);
        Assert.Empty(await journal.GetRemovedAsync());
    }
}

public class OptimizationViewModelTests
{
    [Fact]
    public async Task Preset_selects_and_apply_asks_first()
    {
        var registry = new FakeRegistry();
        var system = new FakeSystemInfoProvider { Elevated = false };
        var engine = new TweakEngine(registry, new InMemoryBackupStore(), system, NullLogger<TweakEngine>.Instance, TimeProvider.System);
        var confirm = new AutoConfirmation();
        var vm = new OptimizationViewModel(engine, confirm, new FakeShellLauncher(), new FakeElevation(false),
            new RecordingActivityLog(), new RecordingNotificationService(),
            new ChangeSafetyService(new FakeRestorePoints(), new FakeSettingsService(), system));

        await vm.LoadAsync();
        vm.SelectedPreset = TweakPreset.Balanced;

        // Without administrator rights only the per-user tweaks of the preset can be selected.
        var expected = TweakCatalog.ForPreset(TweakPreset.Balanced).Where(t => !t.RequiresAdministrator).Select(t => t.Id).ToList();
        Assert.Equal(expected.Count, vm.SelectedCount);
        Assert.True(Assert.Single(vm.Presets, p => p.IsSelected).Preset == TweakPreset.Balanced);
        Assert.True(vm.ShowAdminBanner);
        Assert.DoesNotContain(vm.Tweaks, t => t.IsSelected && t.NeedsElevation);

        await vm.ApplySelectedAsync();

        Assert.Single(confirm.Titles);
        Assert.All(vm.Tweaks.Where(t => expected.Contains(t.Tweak.Id)), t => Assert.True(t.IsApplied, t.Tweak.Id));
        Assert.True(vm.ExplorerRestartSuggested);
        Assert.Contains("needs administrator", vm.Message, StringComparison.Ordinal);
    }

    private sealed class FakeElevation(bool elevated) : IElevationService
    {
        public bool IsElevated => elevated;

        public OperationResult RestartElevated() => OperationResult.Failure("Not in tests.");
    }
}
