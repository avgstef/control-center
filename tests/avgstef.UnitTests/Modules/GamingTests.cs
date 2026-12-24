using System.Text;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Core.Modules;
using avgstef.Core.Optimization;
using avgstef.Modules;
using avgstef.Modules.Gaming;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

public class VdfAndLauncherParsingTests
{
    [Fact]
    public void Vdf_parses_nested_blocks_escapes_and_comments()
    {
        const string Text = """
            // Steam library list
            "libraryfolders"
            {
                "0"
                {
                    "path"    "C:\\Program Files (x86)\\Steam"
                    "apps" { "730" "123" }
                }
                "1" { "path" "D:\\Games\\Steam \"Fast\"" }
            }
            """;
        var root = VdfParser.Parse(Text)["libraryfolders"];
        Assert.NotNull(root);
        Assert.Equal(@"C:\Program Files (x86)\Steam", root!["0"]!.Text("path"));
        Assert.Equal("123", root["0"]!["apps"]!.Text("730"));
        Assert.Equal("D:\\Games\\Steam \"Fast\"", root["1"]!.Text("path"));
    }

    [Fact]
    public void Damaged_vdf_returns_what_could_be_read()
    {
        var root = VdfParser.Parse("\"AppState\" { \"appid\" \"10\" \"name\" ");
        Assert.Equal("10", root["AppState"]?.Text("appid"));
    }

    [Fact]
    public void Steam_manifests_become_games_and_tools_are_skipped()
    {
        using var temp = new TempDirectory();
        var folder = Path.Combine(temp.Path, "steamapps", "common", "Half-Life 2");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "hl2.exe"), new byte[2048]);
        File.WriteAllBytes(Path.Combine(folder, "unins000.exe"), new byte[9000]);

        var game = GameLibraryScanner.ParseSteamManifest("""
            "AppState" { "appid" "220" "name" "Half-Life 2" "installdir" "Half-Life 2" "StateFlags" "4" "SizeOnDisk" "6500000000" }
            """, temp.Path, temp.Path);
        Assert.NotNull(game);
        Assert.Equal("steam:220", game!.Id);
        Assert.Equal(GameLauncher.Steam, game.Launcher);
        Assert.Equal(6_500_000_000, game.SizeBytes);
        Assert.Equal("steam://rungameid/220", game.LaunchUri);
        Assert.EndsWith("hl2.exe", game.ExecutablePath);

        Assert.Null(GameLibraryScanner.ParseSteamManifest("\"AppState\" { \"appid\" \"228980\" \"name\" \"Steamworks Common Redistributables\" \"installdir\" \"x\" }", temp.Path, temp.Path));
        Assert.Null(GameLibraryScanner.ParseSteamManifest("\"AppState\" { \"appid\" \"5\" \"name\" \"Proton 9.0\" \"installdir\" \"x\" }", temp.Path, temp.Path));
        Assert.Null(GameLibraryScanner.ParseSteamManifest("\"AppState\" { \"appid\" \"6\" \"name\" \"Half done\" \"installdir\" \"x\" \"StateFlags\" \"2\" }", temp.Path, temp.Path));
    }

    /// <summary>The same layout as a real record: header, then packed fields.</summary>
    private static byte[] EpicRecord(string app, string exe)
    {
        using var body = new MemoryStream();
        using (var packed = new System.IO.Compression.ZLibStream(body, System.IO.Compression.CompressionMode.Compress, leaveOpen: true))
        using (var data = new BinaryWriter(packed))
        {
            data.Write(new byte[14]);
            foreach (var text in new[] { app, "1.0", exe })
            {
                data.Write(text.Length + 1);
                data.Write(System.Text.Encoding.Latin1.GetBytes(text + "\0"));
            }
        }

        using var file = new MemoryStream();
        using var header = new BinaryWriter(file);
        header.Write(0x44BEC00Cu);
        header.Write(41);
        header.Write(new byte[28]);
        header.Write((byte)1);
        header.Write(21);
        header.Write(body.ToArray());
        return file.ToArray();
    }

    [Theory]
    [InlineData("SugarStaging", "Binaries/Win64/Launcher.exe", "Sugar", "Rocket League")]
    [InlineData("FortniteReleaseBuilds", "FortniteGame/Binaries/Win64/FortniteBootstrapper.exe", "Fortnite", "Fortnite")]
    [InlineData("c8b945ab", "TslGame/Binaries/Win64/ExecPubg.exe", "c8b945ab", "PUBG: BATTLEGROUNDS")]
    [InlineData("abc123", "Game.exe", "abc123", "Red Dead Redemption 2")]
    public void Epic_build_records_name_the_game(string app, string exe, string expectedApp, string expectedName)
    {
        var record = EpicBuildRecord.Read(new MemoryStream(EpicRecord(app, exe)));
        Assert.NotNull(record);
        Assert.Equal((expectedApp, expectedName), EpicBuildRecord.Describe(record, @"C:\Games\RedDeadRedemption2"));
        Assert.Null(EpicBuildRecord.Read(new MemoryStream([1, 2, 3, 4, 5])));
        Assert.Null(EpicBuildRecord.Describe(new EpicBuildRecord("UE_5.6", "", ""), "UE_5.6").App);
    }

    [Fact]
    public void Epic_games_are_found_without_the_launcher_files()
    {
        var root = Directory.CreateTempSubdirectory("avgstef epic").FullName;
        try
        {
            var store = Directory.CreateDirectory(Path.Combine(root, "Program Files", "Epic Games", "rocketleague", ".egstore")).FullName;
            File.WriteAllBytes(Path.Combine(store, "A.manifest"), EpicRecord("SugarStaging", "Binaries/Win64/Launcher.exe"));
            var scanner = new GameLibraryScanner(new FakeRegistry(), Microsoft.Extensions.Logging.Abstractions.NullLogger<GameLibraryScanner>.Instance, new GameScanLocations(Path.Combine(root, "ProgramData"), [root]));
            var game = Assert.Single(scanner.ScanEpic());
            Assert.Equal(("epic:Sugar", "Rocket League"), (game.Id, game.Name));
            Assert.Equal("com.epicgames.launcher://apps/Sugar?action=launch&silent=true", game.LaunchUri);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Epic_manifests_skip_dlc_non_games_and_incomplete_installs()
    {
        const string Game = """{ "DisplayName": "Fortnite", "InstallLocation": "C:\\Games\\Fortnite", "LaunchExecutable": "FortniteGame/Binaries/Win64/FortniteLauncher.exe", "AppName": "Fortnite", "CatalogNamespace": "fn", "CatalogItemId": "4fe7", "InstallSize": 30000, "AppCategories": ["public", "games"] }""";
        var game = GameLibraryScanner.ParseEpicManifest(Game);
        Assert.NotNull(game);
        Assert.Equal(@"C:\Games\Fortnite\FortniteGame\Binaries\Win64\FortniteLauncher.exe", game!.ExecutablePath);
        Assert.StartsWith("com.epicgames.launcher://apps/fn%3A4fe7%3AFortnite", game.LaunchUri);

        Assert.Null(GameLibraryScanner.ParseEpicManifest("""{ "DisplayName": "Pack", "InstallLocation": "C:\\G", "AppName": "Dlc1", "MainGameAppName": "Main" }"""));
        Assert.Null(GameLibraryScanner.ParseEpicManifest("""{ "DisplayName": "Engine", "InstallLocation": "C:\\G", "AppName": "UE", "AppCategories": ["engines"] }"""));
        Assert.Null(GameLibraryScanner.ParseEpicManifest("""{ "DisplayName": "Half", "InstallLocation": "C:\\G", "AppName": "H", "bIsIncompleteInstall": true }"""));
    }

    [Fact]
    public void Xbox_game_config_and_gaming_root_are_read()
    {
        const string Config = """
            <?xml version="1.0" encoding="utf-8"?>
            <Game configVersion="1">
              <Identity Name="Microsoft.Forza" Publisher="CN=Microsoft" Version="1.0.0.0" />
              <ExecutableList><Executable Name="ForzaHorizon5.exe" Id="Game" /></ExecutableList>
              <ShellVisuals DefaultDisplayName="Forza Horizon 5" Square150x150Logo="Logo150.png" />
              <StoreId>9NKX70BBCDRN</StoreId>
            </Game>
            """;
        var game = GameLibraryScanner.ParseXboxConfig(Config, @"C:\XboxGames\Forza Horizon 5");
        Assert.NotNull(game);
        Assert.Equal("Forza Horizon 5", game!.Name);
        Assert.Equal(@"C:\XboxGames\Forza Horizon 5\Content\ForzaHorizon5.exe", game.ExecutablePath);
        Assert.Equal("msxbox://game/?productId=9NKX70BBCDRN", game.LaunchUri);

        var bytes = new List<byte>(Encoding.ASCII.GetBytes("RGBX"));
        bytes.AddRange(BitConverter.GetBytes(1));
        bytes.AddRange(Encoding.Unicode.GetBytes("Games\\Xbox\0"));
        Assert.Equal(new[] { "Games\\Xbox" }, GameLibraryScanner.ParseGamingRoot([.. bytes]));
        Assert.Empty(GameLibraryScanner.ParseGamingRoot(Encoding.ASCII.GetBytes("nope-nope-nope")));
    }

    [Fact]
    public void Xbox_config_with_a_dtd_is_refused()
    {
        const string Hostile = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><Game>&e;</Game>";
        Assert.ThrowsAny<System.Xml.XmlException>(() => GameLibraryScanner.ParseXboxConfig(Hostile, @"C:\XboxGames\X"));
    }

    [Theory]
    [InlineData("\"C:\\Games\\x.exe\",0", @"C:\Games\x.exe")]
    [InlineData(@"C:\Games\x.exe", @"C:\Games\x.exe")]
    [InlineData("", null)]
    public void Uninstall_icon_paths_are_cleaned(string raw, string? expected)
        => Assert.Equal(expected, GameLibraryScanner.CleanIconPath(raw));

    [Fact]
    public void Main_program_guess_skips_installers_and_prefers_unreal_shipping_builds()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "Space Game");
        Directory.CreateDirectory(Path.Combine(root, "SpaceGame", "Binaries", "Win64"));
        Directory.CreateDirectory(Path.Combine(root, "_CommonRedist"));
        File.WriteAllBytes(Path.Combine(root, "SpaceGame.exe"), new byte[400]);
        File.WriteAllBytes(Path.Combine(root, "SpaceGame", "Binaries", "Win64", "SpaceGame-Win64-Shipping.exe"), new byte[90_000]);
        File.WriteAllBytes(Path.Combine(root, "UnityCrashHandler64.exe"), new byte[200_000]);
        File.WriteAllBytes(Path.Combine(root, "_CommonRedist", "vc_redist.x64.exe"), new byte[900_000]);

        Assert.EndsWith("SpaceGame-Win64-Shipping.exe", ExecutableGuess.Pick(root, "Space Game"));
        Assert.Null(ExecutableGuess.Pick(Path.Combine(temp.Path, "missing"), "x"));
    }
}

public class GameSettingsTests
{
    private const string Exe = @"C:\Games\Doom\doom.exe";

    [Fact]
    public void Gpu_pairs_keep_other_values()
    {
        Assert.Equal("SwapEffectUpgradeEnable=1;GpuPreference=2;", GameSettingsFormat.SetPair("SwapEffectUpgradeEnable=1;", "GpuPreference", "2"));
        Assert.Equal("SwapEffectUpgradeEnable=1;", GameSettingsFormat.SetPair("GpuPreference=2;SwapEffectUpgradeEnable=1;", "GpuPreference", null));
        Assert.Null(GameSettingsFormat.SetPair("GpuPreference=1;", "GpuPreference", null));
        Assert.Equal(GpuPreference.HighPerformance, GameSettingsFormat.ParseGpu("GpuPreference=2;"));
        Assert.Equal(GpuPreference.Default, GameSettingsFormat.ParseGpu("GpuPreference=9;"));
    }

    [Fact]
    public void Compatibility_layers_keep_other_flags()
    {
        var layers = GameSettingsFormat.BuildLayers("~ WIN7RTM HIGHDPIAWARE", disableFullscreenOptimizations: true, DpiOverride.SystemEnhanced);
        Assert.Equal("~ WIN7RTM DISABLEDXMAXIMIZEDWINDOWEDMODE GDIDPISCALING DPIUNAWARE", layers);
        Assert.True(GameSettingsFormat.HasFullscreenOptimizationsDisabled(layers));
        Assert.Equal(DpiOverride.SystemEnhanced, GameSettingsFormat.ParseDpi(layers));
        Assert.Equal("~ WIN7RTM", GameSettingsFormat.BuildLayers(layers, false, DpiOverride.None));
        Assert.Null(GameSettingsFormat.BuildLayers("~ HIGHDPIAWARE", false, DpiOverride.None));
    }

    [Fact]
    public void Settings_are_written_where_windows_keeps_them_and_removed_on_reset()
    {
        var registry = new FakeRegistry();
        registry.Seed(RegistryHive.CurrentUser, GameSettingsService.LayersKey, Exe, RegistryValueType.String, "~ RUNASADMIN");
        var store = new GameSettingsService(registry, new FakeSystemInfoProvider { Elevated = true }, NullLogger<GameSettingsService>.Instance);

        var result = store.Write(Exe, new GameSettings(GpuPreference.HighPerformance, true, DpiOverride.Application, GamePriority.High));

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal("GpuPreference=2;", registry.Read(RegistryHive.CurrentUser, GameSettingsService.GpuKey, Exe).Value);
        Assert.Equal("~ RUNASADMIN DISABLEDXMAXIMIZEDWINDOWEDMODE HIGHDPIAWARE", registry.Read(RegistryHive.CurrentUser, GameSettingsService.LayersKey, Exe).Value);
        Assert.Equal(3, registry.Read(RegistryHive.LocalMachine, GameSettingsService.PerfKey(Exe), "CpuPriorityClass").Value);
        Assert.Equal(new GameSettings(GpuPreference.HighPerformance, true, DpiOverride.Application, GamePriority.High), store.Read(Exe));

        Assert.True(store.Write(Exe, GameSettings.Default).Succeeded);
        Assert.False(registry.Read(RegistryHive.CurrentUser, GameSettingsService.GpuKey, Exe).ValueExists);
        Assert.Equal("~ RUNASADMIN", registry.Read(RegistryHive.CurrentUser, GameSettingsService.LayersKey, Exe).Value);
        Assert.False(registry.Read(RegistryHive.LocalMachine, GameSettingsService.PerfKey(Exe), "CpuPriorityClass").ValueExists);
    }

    [Fact]
    public void Priority_needs_administrator_rights_and_relative_paths_are_refused()
    {
        var registry = new FakeRegistry();
        var store = new GameSettingsService(registry, new FakeSystemInfoProvider { Elevated = false }, NullLogger<GameSettingsService>.Instance);

        var result = store.Write(Exe, GameSettings.Default with { Priority = GamePriority.High, Gpu = GpuPreference.PowerSaving });

        Assert.True(result.Succeeded);
        Assert.Contains("administrator", result.Message, StringComparison.Ordinal);
        Assert.Equal(GpuPreference.PowerSaving, store.Read(Exe).Gpu);
        Assert.Equal(GamePriority.Normal, store.Read(Exe).Priority);
        Assert.False(store.Write("doom.exe", GameSettings.Default).Succeeded);
    }

    [Fact]
    public void Global_graphics_options_round_trip()
    {
        var registry = new FakeRegistry();
        var store = new GameSettingsService(registry, new FakeSystemInfoProvider(), NullLogger<GameSettingsService>.Instance);
        Assert.True(store.WriteGlobal(new GlobalGraphicsSettings(true, false)).Succeeded);
        Assert.Equal(new GlobalGraphicsSettings(true, false), store.ReadGlobal());
        Assert.Equal("SwapEffectUpgradeEnable=1;VRROptimizeEnable=0;", registry.Read(RegistryHive.CurrentUser, GameSettingsService.GpuKey, GameSettingsService.GlobalGpuValue).Value);
    }
}

public class GamingLogicTests
{
    [Fact]
    public void Config_normalize_removes_unsafe_and_invalid_entries()
    {
        var config = new GamingConfig
        {
            AppsToClose = ["Discord.exe", "explorer", "csrss", "bad;name", "  ", "DISCORD"],
            CustomGames = [new CustomGame { Name = "", ExecutablePath = @"C:\G\game.exe" }, new CustomGame { ExecutablePath = @"C:\G\notes.txt" }],
            PowerPlan = (BoostPowerPlan)99,
        };
        config.ExecutableOverrides = new Dictionary<string, string> { ["steam:1"] = @"C:\a.exe", ["steam:2"] = "nope" };

        config.Normalize();

        Assert.Equal(new[] { "discord" }, config.AppsToClose);
        Assert.Single(config.CustomGames);
        Assert.Equal("game", config.CustomGames[0].Name);
        Assert.Equal(BoostPowerPlan.HighPerformance, config.PowerPlan);
        Assert.True(config.ExecutableOverrides.ContainsKey("STEAM:1"));
        Assert.False(config.ExecutableOverrides.ContainsKey("steam:2"));
        Assert.Contains("steam:431960", new GamingConfig().IgnoredGameIds);
    }

    [Fact]
    public void Session_findings_name_the_bottleneck()
    {
        var start = new DateTimeOffset(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
        var cpuBound = Enumerable.Range(0, 20).Select(_ => new SessionSample(97, 55, 60, 70)).ToList();
        var report = SessionAnalysis.Summarize("steam:1", "Game", start, start.AddMinutes(30), true, cpuBound);
        Assert.Contains(report.Findings, f => f.Contains("limited by the CPU", StringComparison.Ordinal));
        Assert.Equal(97, report.CpuAverage);
        Assert.Equal(100, report.CpuSaturatedPercent);

        var gpuBound = Enumerable.Range(0, 20).Select(_ => new SessionSample(40, 99, 50, 88)).ToList();
        report = SessionAnalysis.Summarize("steam:1", "Game", start, start.AddMinutes(30), false, gpuBound);
        Assert.Contains(report.Findings, f => f.Contains("limited by the GPU", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Contains("88 °C", StringComparison.Ordinal));

        report = SessionAnalysis.Summarize("steam:1", "Game", start, start.AddSeconds(5), false, [new SessionSample(10, null, 10, null)]);
        Assert.Equal(new[] { "The session was too short for reliable figures." }, report.Findings);

        var noGpu = Enumerable.Range(0, 10).Select(_ => new SessionSample(30, null, 95, null)).ToList();
        report = SessionAnalysis.Summarize("x", "Game", start, start.AddMinutes(10), false, noGpu);
        Assert.Null(report.GpuAverage);
        Assert.Contains(report.Findings, f => f.Contains("did not report graphics", StringComparison.Ordinal));
        Assert.Contains(report.Findings, f => f.Contains("Memory peaked at 95%", StringComparison.Ordinal));
    }

    [Fact]
    public void Latency_statistics_are_computed_from_replies_only()
    {
        var result = new LatencyResult("x", [20, 30, null, 25]);
        Assert.Equal(25, result.Average);
        Assert.Equal(20, result.Minimum);
        Assert.Equal(30, result.Maximum);
        Assert.Equal(7.5, result.Jitter);
        Assert.Equal(25, result.LossPercent);
        Assert.Equal("Packet loss", result.Quality);
        Assert.Equal("Excellent", new LatencyResult("x", [12, 14]).Quality);
        Assert.Equal("No reply", new LatencyResult("x", [null, null]).Quality);
        Assert.Equal(100, new LatencyResult("x", []).LossPercent);
    }

    [Fact]
    public void Dns_query_packets_are_well_formed()
    {
        var packet = DnsPacket.BuildQuery(0x1234, "steam.com");
        Assert.Equal(new byte[] { 0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0, 5 }, packet[..13]);
        Assert.Equal(new byte[] { 3, (byte)'c', (byte)'o', (byte)'m', 0, 0, 1, 0, 1 }, packet[^9..]);
        Assert.True(DnsPacket.IsResponseTo([0x12, 0x34, 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0], 0x1234));
        Assert.False(DnsPacket.IsResponseTo([0x12, 0x34, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0], 0x1234));
        Assert.Throws<ArgumentException>(() => DnsPacket.BuildQuery(1, "bad..name"));
    }

    [Fact]
    public void Process_names_are_cleaned_and_system_processes_protected()
    {
        Assert.Equal("discord", GamingRules.CleanProcessName("Discord.exe"));
        Assert.Null(GamingRules.CleanProcessName("a/b"));
        Assert.True(GamingRules.IsProtectedProcess("EXPLORER"));
        Assert.True(GamingRules.IsProtectedProcess("easyanticheat"));
        Assert.False(GamingRules.IsProtectedProcess("spotify"));
    }

    [Fact]
    public void The_update_center_id_opens_apps_and_updates()
    {
        var catalog = new ModuleCatalog();
        Assert.Equal(ModuleIds.Software, catalog.Find(ModuleIds.Updates)?.Id);
        Assert.Equal("Apps", catalog.Find(ModuleIds.Software)?.Title);
        Assert.NotNull(catalog.Find(ModuleIds.Gaming));
        Assert.Contains(catalog.Search("update center"), m => m.Id == ModuleIds.Software);
        Assert.Contains(catalog.Search("steam"), m => m.Id == ModuleIds.Gaming);
    }

    [Fact]
    public void Navigating_to_updates_opens_the_updates_tab()
    {
        var catalog = new ModuleCatalog();
        var page = new SectionPage();
        var navigation = new NavigationService(catalog, new SinglePageFactory(page), NullLogger<NavigationService>.Instance);

        Assert.True(navigation.NavigateTo(ModuleIds.Updates));
        Assert.Equal(ModuleIds.Software, navigation.CurrentModule?.Id);
        Assert.Equal(new[] { ModuleIds.Updates }, page.Sections);

        Assert.True(navigation.NavigateTo(ModuleIds.Updates));
        Assert.Equal(new[] { ModuleIds.Updates, ModuleIds.Updates }, page.Sections);
    }

    private sealed class SectionPage : IPageWithSections
    {
        public List<string> Sections { get; } = [];

        public string? CurrentSection => null;

        public void ShowSection(string sectionId) => Sections.Add(sectionId);
    }

    private sealed class SinglePageFactory(object page) : IPageViewModelFactory
    {
        public object Create(ModuleDescriptor module) => page;
    }
}

// ====================================================================== Game Boost

public sealed class FakeRunningProcesses : IRunningProcesses
{
    public List<RunningProcess> Processes { get; } = [];

    public List<string> CloseRequests { get; } = [];

    public IReadOnlyList<RunningProcess> Snapshot() => Processes.ToList();

    public int RequestClose(string processName)
    {
        CloseRequests.Add(processName);
        return 1;
    }
}

public sealed class FakePowerPlans : IPowerPlanSwitcher
{
    public static readonly Guid Balanced = Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e");

    public Guid Active { get; set; } = Balanced;

    public Task<Guid?> GetActiveAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(Active);

    public Task<string?> ActivateAsync(BoostPowerPlan plan, CancellationToken cancellationToken = default)
    {
        if (plan != BoostPowerPlan.KeepCurrent)
        {
            Active = Guid.Parse(plan == BoostPowerPlan.HighPerformance ? PowerPlanIds.HighPerformance : PowerPlanIds.UltimateCopy);
        }

        return Task.FromResult<string?>(null);
    }

    public Task<string?> ActivateAsync(Guid plan, CancellationToken cancellationToken = default)
    {
        Active = plan;
        return Task.FromResult<string?>(null);
    }
}

public sealed class FakeLibraryScanner(IReadOnlyList<GameInfo> games) : IGameLibraryScanner
{
    public Task<IReadOnlyList<GameInfo>> ScanAsync(IReadOnlyList<CustomGame> custom, CancellationToken cancellationToken = default) => Task.FromResult(games);
}

public sealed class GameBoostTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeRegistry _registry = new();
    private readonly FakeRunningProcesses _processes = new();
    private readonly FakePowerPlans _power = new();
    private readonly RecordingNotificationService _notifications = new();
    private readonly FakeAppPaths _paths;
    private readonly GamingConfigStore _config;
    private readonly GameSessionStore _sessions;
    private readonly BoostStateStore _state;
    private readonly GameInfo _game;

    public GameBoostTests()
    {
        _paths = new FakeAppPaths(_temp.Path);
        _paths.EnsureDirectoriesExist();
        _config = new GamingConfigStore(_paths, NullLogger<GamingConfigStore>.Instance);
        _sessions = new GameSessionStore(_paths, NullLogger<GameSessionStore>.Instance);
        _state = new BoostStateStore(_paths, NullLogger<BoostStateStore>.Instance);
        var folder = Path.Combine(_temp.Path, "Games", "Neon Racer");
        _game = new GameInfo("steam:42", "Neon Racer", GameLauncher.Steam, folder, Path.Combine(folder, "racer.exe"), null, "steam://rungameid/42", null);
    }

    public void Dispose() => _temp.Dispose();

    private GameBoostService Create(bool elevated = true)
    {
        var performance = new FakePerformanceSource();
        var service = new GameBoostService(
            new FakeLibraryScanner([_game]), _processes, _power, _registry, new FakeSystemInfoProvider { Elevated = elevated }, performance,
            new LiveMonitorService(performance, NullLogger<LiveMonitorService>.Instance), _config, _sessions, _state, _notifications,
            new RecordingActivityLog(), TimeProvider.System, NullLogger<GameBoostService>.Instance);
        service.SetLibraryForTests([_game]);
        return service;
    }

    private void Configure(Action<GamingConfig> change)
    {
        var config = _config.Current;
        change(config);
        Assert.True(_config.Save(config));
    }

    [Fact]
    public async Task A_boosted_session_changes_settings_and_puts_everything_back()
    {
        Configure(c =>
        {
            c.BoostEnabled = true;
            c.PowerPlan = BoostPowerPlan.HighPerformance;
            c.PauseWindowsUpdate = true;
            c.AppsToClose = ["discord"];
        });
        var service = Create();
        _processes.Processes.Add(new RunningProcess(4, "explorer", @"C:\Windows\explorer.exe"));

        await service.TickAsync();
        Assert.False(service.IsGameRunning);

        _processes.Processes.Add(new RunningProcess(900, "racer", Path.Combine(_game.InstallPath, "racer.exe")));
        await service.TickAsync();

        Assert.True(service.IsGameRunning);
        Assert.True(service.IsBoostActive);
        Assert.True(service.HoldBackgroundWork);
        Assert.Equal(Guid.Parse(PowerPlanIds.HighPerformance), _power.Active);
        Assert.Equal(new[] { "discord" }, _processes.CloseRequests);
        Assert.True(_registry.Read(RegistryHive.LocalMachine, GameBoostService.PauseKey, "PauseUpdatesExpiryTime").ValueExists);
        Assert.NotNull(_state.Load());

        await service.TickAsync(); // one sample while playing

        _processes.Processes.RemoveAll(p => p.Id == 900);
        await service.TickAsync();
        Assert.True(service.IsGameRunning); // one missed tick is tolerated (launcher → game restarts)
        await service.TickAsync();

        Assert.False(service.IsGameRunning);
        Assert.Equal(FakePowerPlans.Balanced, _power.Active);
        Assert.False(_registry.Read(RegistryHive.LocalMachine, GameBoostService.PauseKey, "PauseUpdatesExpiryTime").ValueExists);
        Assert.Null(_state.Load());
        var report = Assert.Single(_sessions.All);
        Assert.Equal("Neon Racer", report.GameName);
        Assert.True(report.Boosted);
    }

    [Fact]
    public async Task Without_boost_a_session_is_only_recorded()
    {
        var service = Create();
        _processes.Processes.Add(new RunningProcess(900, "racer", Path.Combine(_game.InstallPath, "bin", "racer.exe")));
        await service.TickAsync();
        await service.TickAsync();

        Assert.True(service.IsGameRunning);
        Assert.False(service.IsBoostActive);
        Assert.Equal(FakePowerPlans.Balanced, _power.Active);
        Assert.Empty(_processes.CloseRequests);
    }

    [Fact]
    public async Task Ignored_games_and_helpers_do_not_start_sessions()
    {
        Configure(c => c.IgnoredGameIds.Add("steam:42"));
        var service = Create();
        _processes.Processes.Add(new RunningProcess(900, "racer", Path.Combine(_game.InstallPath, "racer.exe")));
        await service.TickAsync();
        Assert.False(service.IsGameRunning);

        Configure(c => c.IgnoredGameIds.Clear());
        _processes.Processes.Clear();
        _processes.Processes.Add(new RunningProcess(901, "UnityCrashHandler64", Path.Combine(_game.InstallPath, "UnityCrashHandler64.exe")));
        await service.TickAsync();
        Assert.False(service.IsGameRunning);
    }

    [Fact]
    public async Task Windows_update_is_not_paused_without_administrator_rights()
    {
        Configure(c =>
        {
            c.BoostEnabled = true;
            c.PauseWindowsUpdate = true;
            c.PowerPlan = BoostPowerPlan.KeepCurrent;
        });
        var service = Create(elevated: false);
        _processes.Processes.Add(new RunningProcess(900, "racer", Path.Combine(_game.InstallPath, "racer.exe")));
        await service.TickAsync();

        Assert.True(service.IsBoostActive);
        Assert.False(_registry.Read(RegistryHive.LocalMachine, GameBoostService.PauseKey, "PauseUpdatesExpiryTime").ValueExists);
        Assert.Contains(_notifications.Posted, n => n.Message.Contains("administrator", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_existing_longer_pause_is_left_alone_and_restored_untouched()
    {
        var later = DateTimeOffset.UtcNow.AddDays(7).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        _registry.Seed(RegistryHive.LocalMachine, GameBoostService.PauseKey, "PauseUpdatesExpiryTime", RegistryValueType.String, later);
        var service = Create();
        var state = new BoostState();

        Assert.NotNull(service.PauseWindowsUpdate(state));
        Assert.Null(state.PreviousPauseValues);
        Assert.Equal(later, _registry.Read(RegistryHive.LocalMachine, GameBoostService.PauseKey, "PauseUpdatesExpiryTime").Value);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Changes_left_by_an_interrupted_boost_are_restored()
    {
        var service = Create();
        _power.Active = Guid.Parse(PowerPlanIds.HighPerformance);
        _registry.Seed(RegistryHive.LocalMachine, GameBoostService.PauseKey, "PauseUpdatesExpiryTime", RegistryValueType.String, "2026-12-12T10:00:00Z");
        var leftover = new BoostState
        {
            GameName = "Neon Racer",
            PreviousPowerPlan = FakePowerPlans.Balanced,
            PreviousPauseValues = new Dictionary<string, string?> { ["PauseUpdatesExpiryTime"] = null },
        };
        _state.Save(leftover);

        await service.RestoreAsync(_state.Load()!);

        Assert.Equal(FakePowerPlans.Balanced, _power.Active);
        Assert.False(_registry.Read(RegistryHive.LocalMachine, GameBoostService.PauseKey, "PauseUpdatesExpiryTime").ValueExists);
        Assert.Null(_state.Load());
    }

    [Fact]
    public void Broad_folders_never_identify_a_game()
    {
        GameInfo Game(string folder) => _game with { InstallPath = folder };
        Assert.Null(GameBoostService.UsableFolder(Game(@"C:\")));
        Assert.Null(GameBoostService.UsableFolder(Game(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))));
        Assert.Equal(_game.InstallPath + "\\", GameBoostService.UsableFolder(_game));
    }

    [Fact]
    public void Custom_games_match_their_exact_program_only()
    {
        var custom = new GameInfo("custom:x", "Tool", GameLauncher.Custom, @"C:\Tools", @"C:\Tools\tool.exe", null, null, null);
        Assert.Null(GameBoostService.FindRunningGame([new RunningProcess(1, "other", @"C:\Tools\other.exe")], [custom]));
        Assert.Same(custom, GameBoostService.FindRunningGame([new RunningProcess(1, "tool", @"C:\Tools\tool.exe")], [custom]));
    }

    [Fact]
    public void Session_reports_are_kept_newest_first_and_capped()
    {
        for (var i = 0; i < GameSessionStore.MaxReports + 5; i++)
        {
            var start = DateTimeOffset.UtcNow.AddMinutes(i);
            _sessions.Add(new GameSessionReport { GameName = $"G{i}", Started = start, Ended = start.AddMinutes(1) });
        }

        var reloaded = new GameSessionStore(_paths, NullLogger<GameSessionStore>.Instance).All;
        Assert.Equal(GameSessionStore.MaxReports, reloaded.Count);
        Assert.Equal($"G{GameSessionStore.MaxReports + 4}", reloaded[0].GameName);
    }
}
