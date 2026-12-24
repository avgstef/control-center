using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Collections;
using avgstef.Core.Configuration;
using avgstef.Core.Drivers;
using avgstef.Core.Maintenance;
using avgstef.Core.Monitoring;
using avgstef.Core.Optimization;
using avgstef.Core.Personalization;
using avgstef.Core.Results;
using avgstef.Core.Software;
using avgstef.Core.SystemInfo;
using avgstef.Core.Updates;
using avgstef.Modules.Maintenance;
using avgstef.Modules.Personalization;
using avgstef.UnitTests.App;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.SystemInfo;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Modules;

// ====================================================================== Phase 6: Personalization

internal sealed class FakeWallpaper : IWallpaperService
{
    public string? Current { get; set; }

    public string? GetCurrent() => Current;

    public OperationResult Set(string path)
    {
        if (!WallpaperFiles.IsAcceptable(path))
        {
            return OperationResult.Failure("Not an image.");
        }

        Current = path;
        return OperationResult.Success("Wallpaper changed.");
    }
}

internal sealed class RecordingBroadcaster : ISettingsBroadcaster
{
    public int Count { get; private set; }

    public void NotifySettingsChanged() => Count++;
}

public sealed class PersonalizationServiceTests : IDisposable
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    private readonly TempDirectory _temp = new();
    private readonly FakeRegistry _registry = new();
    private readonly FakeWallpaper _wallpaper = new();
    private readonly RecordingBroadcaster _broadcaster = new();
    private readonly FakeSystemInfoProvider _systemInfo = new();

    public void Dispose() => _temp.Dispose();

    private PersonalizationService Create() => new(
        _registry, _wallpaper, _broadcaster, _systemInfo, new FakeAppPaths(_temp.Path),
        new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero)),
        NullLogger<PersonalizationService>.Instance);

    private static WindowsOption Option(string id) => WindowsOptionCatalog.Find(id)!;

    [Fact]
    public void Missing_values_read_as_the_windows_default()
    {
        var service = Create();
        Assert.Equal("light", service.ReadCurrent(Option("theme.apps")));
        Assert.Equal("show", service.ReadCurrent(Option("taskbar.taskview")));
    }

    [Fact]
    public void Unknown_values_read_as_custom()
    {
        _registry.Seed(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", RegistryValueType.DWord, 3);
        Assert.Null(Create().ReadCurrent(Option("taskbar.search")));
    }

    [Fact]
    public async Task Applying_a_choice_writes_verifies_broadcasts_and_saves_undo()
    {
        var service = Create();

        var result = await service.ApplyChoiceAsync("theme.apps", "dark");

        Assert.True(result.Succeeded);
        Assert.Single(result.Applied);
        Assert.Equal(0, _registry.Read(RegistryHive.CurrentUser, Personalize, "AppsUseLightTheme").Value);
        Assert.Equal(1, _broadcaster.Count);
        Assert.True(service.HasUndo);
    }

    [Fact]
    public async Task Choosing_the_current_value_changes_nothing()
    {
        var service = Create();
        var result = await service.ApplyChoiceAsync("theme.apps", "light");

        Assert.False(result.ChangedAnything);
        Assert.Equal(0, _broadcaster.Count);
        Assert.False(service.HasUndo);
    }

    [Fact]
    public async Task Undo_restores_the_previous_choice()
    {
        var service = Create();
        await service.ApplyChoiceAsync("theme.windows", "dark");

        var undo = await service.UndoLastAsync();

        Assert.True(undo.Succeeded);
        Assert.Equal("light", service.ReadCurrent(Option("theme.windows")));
        Assert.False(service.HasUndo);
    }

    [Fact]
    public async Task A_refused_write_is_reported_and_nothing_is_left_changed()
    {
        _registry.FailWrite = (_, name) => name == "TaskbarDa";
        var service = Create();

        var result = await service.ApplyChoiceAsync("taskbar.widgets", "hide");

        Assert.False(result.Succeeded);
        Assert.Contains("protects", Assert.Single(result.Failed), StringComparison.Ordinal);
        Assert.False(_registry.Read(RegistryHive.CurrentUser, Advanced, "TaskbarDa").ValueExists);
        Assert.Equal("show", service.ReadCurrent(Option("taskbar.widgets")));
    }

    [Fact]
    public async Task A_silently_ignored_write_is_not_reported_as_success()
    {
        _registry.IgnoredValues.Add("UseCompactMode");
        var result = await Create().ApplyChoiceAsync("explorer.compact", "on");

        Assert.False(result.Succeeded);
        Assert.Contains("did not keep", Assert.Single(result.Failed), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explorer_restart_is_flagged_only_for_options_that_need_it()
    {
        var service = Create();
        Assert.True((await service.ApplyChoiceAsync("taskbar.combine", "never")).NeedsExplorerRestart);
        Assert.False((await service.ApplyChoiceAsync("theme.apps", "dark")).NeedsExplorerRestart);
    }

    [Fact]
    public void Options_newer_than_this_windows_are_hidden()
    {
        _systemInfo.OperatingSystem = new("Windows 10 Pro", "Professional", "22H2", 19045, 1, "X64");
        var ids = Create().Options.Select(o => o.Id).ToList();

        Assert.DoesNotContain("taskbar.alignment", ids);
        Assert.DoesNotContain("start.layout", ids);
        Assert.Contains("theme.apps", ids);
    }

    [Fact]
    public async Task Wallpaper_must_be_an_existing_local_image()
    {
        var service = Create();
        var result = await service.SetWallpaperAsync(Path.Combine(_temp.Path, "missing.jpg"));
        Assert.False(result.WallpaperChanged);
        Assert.Single(result.Failed);

        var image = Path.Combine(_temp.Path, "beach.jpg");
        await File.WriteAllBytesAsync(image, [0xFF, 0xD8, 0xFF]);
        var ok = await service.SetWallpaperAsync(image);
        Assert.True(ok.WallpaperChanged);
        Assert.Equal(image, _wallpaper.Current);
    }

    [Fact]
    public async Task Imported_profiles_keep_only_known_settings()
    {
        var path = Path.Combine(_temp.Path, "shared.json");
        await File.WriteAllTextAsync(path, """
        {
          "format": "avgstef.personalization",
          "schemaVersion": 1,
          "name": "Shared look",
          "choices": {
            "theme.apps": "dark",
            "theme.windows": "purple",
            "evil.command": "format c:"
          },
          "wallpaper": "\\\\server\\share\\x.jpg"
        }
        """);

        var result = await Create().ImportAsync(path);

        Assert.True(result.Succeeded);
        Assert.Equal("dark", Assert.Single(result.Profile!.Choices).Value);
        Assert.Null(result.Profile.Wallpaper);
        Assert.Equal(3, result.Warnings.Count);
    }

    [Theory]
    [InlineData("""{ "format": "something-else", "schemaVersion": 1 }""")]
    [InlineData("""{ "format": "avgstef.personalization", "schemaVersion": 99 }""")]
    [InlineData("not json at all")]
    [InlineData("[1, 2, 3]")]
    public async Task Invalid_profiles_are_rejected(string json)
    {
        var path = Path.Combine(_temp.Path, "bad.json");
        await File.WriteAllTextAsync(path, json);

        var result = await Create().ImportAsync(path);

        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    [Fact]
    public async Task Oversized_profiles_are_rejected()
    {
        var path = Path.Combine(_temp.Path, "huge.json");
        await File.WriteAllTextAsync(path, new string(' ', PersonalizationService.MaxProfileBytes + 10));
        Assert.False((await Create().ImportAsync(path)).Succeeded);
    }

    [Fact]
    public async Task Profiles_round_trip_and_can_be_listed_and_deleted()
    {
        var service = Create();
        await service.ApplyChoiceAsync("explorer.hidden", "show");
        var captured = service.CaptureCurrent("My look");
        await service.SaveProfileAsync(captured);

        var saved = Assert.Single(await service.ListSavedAsync());
        Assert.Equal("My look", saved.Name);
        Assert.Equal("show", saved.Choices["explorer.hidden"]);

        service.DeleteProfile("My look");
        Assert.Empty(await service.ListSavedAsync());
    }

    [Fact]
    public void Compare_lists_only_what_would_change()
    {
        var service = Create();
        var profile = new PersonalizationProfile("Test", new Dictionary<string, string>
        {
            ["theme.apps"] = "light",
            ["theme.windows"] = "dark",
        }, null, DateTimeOffset.UtcNow);

        var difference = Assert.Single(service.Compare(profile));
        Assert.Equal("theme.windows", difference.OptionId);
        Assert.Equal("Light", difference.CurrentLabel);
        Assert.Equal("Dark", difference.NewLabel);
    }

    [Fact]
    public void Built_in_profiles_only_use_real_choices()
    {
        foreach (var profile in WindowsOptionCatalog.BuiltInProfiles)
        {
            Assert.True(profile.IsBuiltIn);
            Assert.All(profile.Choices, c => Assert.NotNull(WindowsOptionCatalog.Find(c.Key)?.FindChoice(c.Value)));
        }

        var defaults = WindowsOptionCatalog.BuiltInProfiles.Single(p => p.Name == "Windows defaults");
        Assert.All(defaults.Choices, c => Assert.True(WindowsOptionCatalog.Find(c.Key)!.FindChoice(c.Value)!.IsWindowsDefault));
    }

    [Fact]
    public void Catalog_ids_are_unique_and_every_option_has_one_default_at_most()
    {
        var ids = WindowsOptionCatalog.All.Select(o => o.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(WindowsOptionCatalog.All, o => Assert.True(o.Choices.Count(c => c.IsWindowsDefault) <= 1, o.Id));
        Assert.All(WindowsOptionCatalog.All, o => Assert.True(o.Choices.Count >= 2, o.Id));
    }

    [Fact]
    public void Profile_names_are_cleaned()
    {
        Assert.Equal("Night", PersonalizationService.CleanName("  Night\u0007 "));
        Assert.Equal("My profile", PersonalizationService.CleanName("   "));
        Assert.Equal(PersonalizationService.MaxProfileNameLength, PersonalizationService.CleanName(new string('a', 200)).Length);
    }
}

// ====================================================================== Phase 7: Updates, drivers, monitoring

public class UpdateScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 13, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Checks_are_due_after_the_interval_and_never_when_off()
    {
        Assert.True(UpdateSchedule.IsDue(null, 24, Now));
        Assert.False(UpdateSchedule.IsDue(Now.AddHours(-2), 24, Now));
        Assert.True(UpdateSchedule.IsDue(Now.AddHours(-25), 24, Now));
        Assert.False(UpdateSchedule.IsDue(null, 0, Now));
    }

    [Theory]
    [InlineData(12, 14, 13, true)]
    [InlineData(12, 14, 14, false)]
    [InlineData(22, 2, 23, true)]
    [InlineData(22, 2, 1, true)]
    [InlineData(22, 2, 3, false)]
    [InlineData(5, 5, 5, false)]
    public void Maintenance_window_handles_midnight(int start, int end, int hour, bool expected)
        => Assert.Equal(expected, UpdateSchedule.IsInWindow(start, end, hour));

    [Fact]
    public void Pins_match_case_insensitively()
        => Assert.True(UpdateSchedule.IsPinned(["Mozilla.Firefox"], "mozilla.firefox"));
}

public class AlertRuleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Alerts_need_a_sustained_reading_and_respect_the_cooldown()
    {
        var rule = new SustainedThreshold(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(30));

        Assert.False(rule.Observe(95, 90, T0));
        Assert.False(rule.Observe(95, 90, T0.AddSeconds(30)));
        Assert.True(rule.Observe(95, 90, T0.AddSeconds(61)));
        Assert.False(rule.Observe(95, 90, T0.AddMinutes(5)));
        Assert.True(rule.Observe(95, 90, T0.AddMinutes(32)));
    }

    [Fact]
    public void A_dip_below_the_threshold_restarts_the_clock()
    {
        var rule = new SustainedThreshold(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(30));
        rule.Observe(95, 90, T0);
        rule.Observe(50, 90, T0.AddSeconds(40));
        Assert.False(rule.Observe(95, 90, T0.AddSeconds(70)));
    }

    [Fact]
    public async Task Alert_service_posts_one_warning_for_a_busy_processor()
    {
        var settings = new FakeSettingsService();
        var notifications = new RecordingNotificationService();
        var time = new FixedTimeProvider(T0);
        var alerts = new AlertService(
            new LiveMonitorService(new FakePerformanceSource(), NullLogger<LiveMonitorService>.Instance),
            settings, new FakeSystemInfoProvider(), notifications, time, NullLogger<AlertService>.Instance);

        PerformanceSample Busy() => new(time.Now, 97, null, null, BatteryStatus.NoBattery);
        await alerts.EvaluateAsync(Busy());
        time.Now = T0.AddSeconds(61);
        await alerts.EvaluateAsync(Busy());
        time.Now = T0.AddSeconds(90);
        await alerts.EvaluateAsync(Busy());

        Assert.Single(notifications.Posted, n => n.Title.Contains("Processor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Alert_service_stays_quiet_when_alerts_are_off()
    {
        var settings = new FakeSettingsService();
        settings.SetCurrent(new AppSettings { AlertsEnabled = false });
        var notifications = new RecordingNotificationService();
        var time = new FixedTimeProvider(T0);
        var alerts = new AlertService(
            new LiveMonitorService(new FakePerformanceSource(), NullLogger<LiveMonitorService>.Instance),
            settings, new FakeSystemInfoProvider(), notifications, time, NullLogger<AlertService>.Instance);

        await alerts.EvaluateAsync(new PerformanceSample(T0, 99, null, null, BatteryStatus.NoBattery));
        time.Now = T0.AddMinutes(5);
        await alerts.EvaluateAsync(new PerformanceSample(time.Now, 99, null, null, BatteryStatus.NoBattery));

        Assert.Empty(notifications.Posted);
    }

    [Fact]
    public async Task Alerts_name_the_program_wait_for_the_end_of_a_game_and_notice_heat()
    {
        var notifications = new RecordingNotificationService();
        var time = new FixedTimeProvider(T0);
        var game = new GameState { IsGameRunning = true };
        var heat = new Heat { Celsius = 88 };
        var alerts = new AlertService(
            new LiveMonitorService(new FakePerformanceSource(), NullLogger<LiveMonitorService>.Instance),
            new FakeSettingsService(), new FakeSystemInfoProvider(), notifications, time, NullLogger<AlertService>.Instance, game, new Load(), heat);
        async Task Minutes(int count)
        {
            for (var i = 0; i < count * 3; i++)
            {
                time.Now = time.Now.AddSeconds(20);
                await alerts.EvaluateAsync(new PerformanceSample(time.Now, 97, null, null, BatteryStatus.NoBattery));
            }
        }

        await Minutes(10);
        Assert.Empty(notifications.Posted);

        game.IsGameRunning = false;
        await Minutes(5);

        Assert.Equal(2, notifications.Posted.Count);
        Assert.Contains(notifications.Posted, n => n.Message.Contains("Browser uses the most, 71% of the processor.", StringComparison.Ordinal));
        Assert.Contains(notifications.Posted, n => n.Title.Contains("hot without a game", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_busiest_program_is_really_found()
    {
        using var stop = new CancellationTokenSource();
        var work = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Math.Sqrt(2);
            }
        });
        var share = await new ProcessLoad().BusiestAsync();
        await stop.CancelAsync();
        await work;

        Assert.NotNull(share);
        Assert.InRange(share.Amount, 1, 101);
        Assert.True((await new ProcessLoad().LargestAsync())!.Amount > 1_000_000);
    }

    private sealed class GameState : avgstef.Core.Gaming.IGameSessionState
    {
        public bool IsGameRunning { get; set; }

        public bool HoldBackgroundWork => IsGameRunning;
    }

    private sealed class Load : IProcessLoad
    {
        public Task<ProgramShare?> BusiestAsync() => Task.FromResult<ProgramShare?>(new ProgramShare("Browser", 71));

        public Task<ProgramShare?> LargestAsync() => Task.FromResult<ProgramShare?>(null);
    }

    private sealed class Heat : avgstef.Core.Gaming.IGpuTemperatureSource
    {
        public double? Celsius { get; set; }

        public double? Sample() => Celsius;
    }
}

public class SeriesMathTests
{
    [Fact]
    public void Take_last_returns_the_newest_values()
        => Assert.Equal(new double[] { 3, 4 }, SeriesMath.TakeLast([1, 2, 3, 4], 2));

    [Fact]
    public void Downsample_averages_buckets()
    {
        var result = SeriesMath.Downsample([1, 3, 5, 7], 2);
        Assert.Equal(new double[] { 2, 6 }, result);
    }

    [Fact]
    public void Short_series_are_left_alone()
        => Assert.Equal(new double[] { 1, 2 }, SeriesMath.Downsample([1, 2], 120));
}

public class DriverModelTests
{
    [Fact]
    public void Problem_codes_are_explained()
    {
        var device = new ProblemDevice("Unknown device", "Other", null, null, 28);
        Assert.True(device.IsMissingDriver);
        Assert.Equal("No driver is installed.", device.Problem);
        Assert.Contains("999", DeviceProblems.Describe(999), StringComparison.Ordinal);
    }

    [Fact]
    public void Microsoft_drivers_are_inbox_and_age_is_whole_years()
    {
        var driver = new DriverInfo("Disk", "Disk drives", null, "Microsoft", "10.0", new DateTimeOffset(2006, 6, 21, 0, 0, 0, TimeSpan.Zero), null, true, null, null);
        Assert.True(driver.IsInbox);
        Assert.Equal(20, driver.AgeYears(new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Gpu_counter_instances_group_by_adapter()
    {
        Assert.Equal("luid_0x00000000_0x0000C6F1",
            WmiGpuLoadSource.AdapterKey("pid_1234_luid_0x00000000_0x0000C6F1_phys_0_eng_0_engtype_3D"));
    }

    [Fact]
    public void Disk_rows_show_reported_counters_only()
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var with = HardwareMonitorViewModel.DiskRows(
            new PhysicalDiskInfo("SSD", DiskMediaType.Ssd, "NVMe", 1_000_000_000, DiskHealth.Healthy, new DiskReliability(41, 3, 1200, null)), culture);
        Assert.Contains(with, r => r.Label == "Temperature" && r.Value == "41 °C");
        Assert.DoesNotContain(with, r => r.Label == "Read errors");

        var without = HardwareMonitorViewModel.DiskRows(new PhysicalDiskInfo("HDD", DiskMediaType.Hdd, "SATA", 1, DiskHealth.Unknown), culture);
        Assert.Contains(without, r => r.Label == "Drive counters");
    }
}

internal sealed class FakeWindowsUpdate : IWindowsUpdateClient
{
    public List<WindowsUpdateItem> Pending { get; } = [];

    public Task<WindowsUpdateScan> SearchAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new WindowsUpdateScan(Pending.ToList(), DateTimeOffset.Now));

    public Task<IReadOnlyList<UpdateHistoryEntry>> GetHistoryAsync(int maxCount, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<UpdateHistoryEntry>>([]);

    public bool IsRestartPending() => false;
}

public class UpdateCenterServiceTests
{
    private static (UpdateCenterService Service, FakeWinGetClient WinGet, FakeSettingsService Settings) Create()
    {
        var winget = new FakeWinGetClient();
        winget.Upgrades.Add(new WinGetPackage("Mozilla Firefox", "Mozilla.Firefox", "132.0", "133.0", "winget"));
        winget.Upgrades.Add(new WinGetPackage("VLC media player", "VideoLAN.VLC", "3.0.20", "3.0.21", "winget"));
        var settings = new FakeSettingsService();
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 13, 0, 0, TimeSpan.Zero));
        var notifications = new RecordingNotificationService();
        var activity = new RecordingActivityLog();
        var queue = new SoftwareQueueService(winget, new InMemoryHistoryStore(), activity, notifications, NullLogger<SoftwareQueueService>.Instance, time);
        var service = new UpdateCenterService(winget, new FakeWindowsUpdate(), settings, queue,
            new LiveMonitorService(new FakePerformanceSource(), NullLogger<LiveMonitorService>.Instance),
            notifications, activity, time, NullLogger<UpdateCenterService>.Instance);
        return (service, winget, settings);
    }

    [Fact]
    public async Task Checking_lists_updates_and_records_the_time()
    {
        var (service, _, settings) = Create();
        await service.CheckSoftwareAsync();

        Assert.Equal(2, service.SoftwareUpdates.Count);
        Assert.NotNull(settings.Current.LastUpdateCheck);
    }

    [Fact]
    public async Task Pinned_apps_are_excluded_and_the_pin_is_saved()
    {
        var (service, _, settings) = Create();
        await service.CheckSoftwareAsync();

        await service.SetPinnedAsync("Mozilla.Firefox", pinned: true);

        Assert.Contains("Mozilla.Firefox", settings.Current.PinnedPackageIds);
        Assert.Equal("VideoLAN.VLC", Assert.Single(service.UnpinnedUpdates).Id);
    }

    [Fact]
    public async Task Notify_mode_never_installs()
    {
        var (service, winget, _) = Create();
        await service.CheckSoftwareAsync();

        await service.AutoInstallIfAllowedAsync(new DateTimeOffset(2026, 12, 11, 13, 0, 0, TimeSpan.Zero));

        Assert.Empty(winget.Operations);
    }

    [Fact]
    public async Task Maintenance_window_installs_unpinned_updates_only_inside_the_window()
    {
        var (service, winget, settings) = Create();
        var configured = settings.Current;
        configured.SoftwareUpdateMode = SoftwareUpdateMode.InstallInWindow;
        configured.MaintenanceWindowStartHour = 12;
        configured.MaintenanceWindowEndHour = 14;
        configured.PinnedPackageIds.Add("Mozilla.Firefox");
        settings.SetCurrent(configured);
        await service.CheckSoftwareAsync();

        await service.AutoInstallIfAllowedAsync(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
        Assert.Empty(winget.Operations);

        await service.AutoInstallIfAllowedAsync(new DateTimeOffset(2026, 12, 11, 13, 0, 0, TimeSpan.Zero));
        var operation = Assert.Single(winget.Operations);
        Assert.Equal((SoftwareOperationKind.Upgrade, "VideoLAN.VLC"), operation);
    }
}

public class AppSettingsPhaseSevenTests
{
    [Fact]
    public void New_settings_are_validated()
    {
        var settings = new AppSettings
        {
            UpdateCheckIntervalHours = 5,
            MaintenanceWindowStartHour = 30,
            CpuAlertPercent = 10,
            LowDiskAlertPercent = 90,
            CleanupReminderDays = 3,
            Font = (UiFont)42,
            PinnedPackageIds = ["Mozilla.Firefox", "mozilla.firefox", "bad id; rm", "", "VideoLAN.VLC"],
        };

        var issues = AppSettingsValidator.Normalize(settings);

        Assert.Equal(24, settings.UpdateCheckIntervalHours);
        Assert.Equal(12, settings.MaintenanceWindowStartHour);
        Assert.Equal(90, settings.CpuAlertPercent);
        Assert.Equal(10, settings.LowDiskAlertPercent);
        Assert.Equal(30, settings.CleanupReminderDays);
        Assert.Equal(UiFont.Auto, settings.Font);
        Assert.Equal(new[] { "Mozilla.Firefox", "VideoLAN.VLC" }, settings.PinnedPackageIds.ToArray());
        Assert.True(issues.Count >= 6);
    }

    [Fact]
    public void Clone_copies_the_pinned_list()
    {
        var original = new AppSettings();
        original.PinnedPackageIds.Add("A.B");
        var copy = original.Clone();
        copy.PinnedPackageIds.Add("C.D");

        Assert.Single(original.PinnedPackageIds);
        Assert.False(original.HasSameValues(copy));
    }

    [Fact]
    public void Fonts_prefer_sf_pro_and_fall_back_to_segoe()
    {
        Assert.Contains("Segoe UI", ThemeService.ResolveFont(UiFont.Auto).Text, StringComparison.Ordinal);
        Assert.EndsWith("Segoe UI", ThemeService.ResolveFont(UiFont.SanFrancisco).Text, StringComparison.Ordinal);
        Assert.StartsWith("Segoe", ThemeService.ResolveFont(UiFont.Segoe).Display, StringComparison.Ordinal);
    }
}

// ====================================================================== Phase 8: Maintenance

internal sealed class FakeProcesses : IProcessInspector
{
    public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsRunning(string processName) => Running.Contains(processName);
}

public sealed class CleanupServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeProcesses _processes = new();

    public void Dispose() => _temp.Dispose();

    private string MakeFile(string relative, int bytes, TimeSpan age)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    private CleanupService Create(params CleanupRule[] rules)
        => new(rules, _processes, new avgstef.WindowsIntegration.Maintenance.WindowsSafeDelete(), TimeProvider.System, NullLogger<CleanupService>.Instance);

    private CleanupRule Rule(TimeSpan minimumAge, IReadOnlyList<string>? blockers = null)
        => new("test", "Test files", "Test", "Icon.Folder", [_temp.Path], ["*"], minimumAge, BlockingProcesses: blockers);

    [Fact]
    public async Task Scan_offers_only_files_older_than_the_minimum_age()
    {
        MakeFile("old.tmp", 100, TimeSpan.FromDays(3));
        MakeFile(Path.Combine("sub", "older.tmp"), 50, TimeSpan.FromDays(5));
        MakeFile("fresh.tmp", 10, TimeSpan.Zero);

        var scan = Assert.Single(await Create(Rule(TimeSpan.FromDays(1))).ScanAsync());

        Assert.Equal(2, scan.FileCount);
        Assert.Equal(150, scan.Bytes);
    }

    [Fact]
    public async Task Cleaning_deletes_only_scanned_files_and_counts_what_was_freed()
    {
        var old = MakeFile("old.tmp", 100, TimeSpan.FromDays(3));
        var fresh = MakeFile("fresh.tmp", 10, TimeSpan.Zero);
        var service = Create(Rule(TimeSpan.FromDays(1)));
        var scan = await service.ScanAsync();
        var afterScan = MakeFile("arrived-later.tmp", 20, TimeSpan.FromDays(9));

        var report = await service.CleanAsync(scan);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(afterScan));
        Assert.Equal(1, report.Deleted);
        Assert.Equal(100, report.FreedBytes);
    }

    [Fact]
    public async Task Files_changed_after_the_scan_are_skipped()
    {
        var file = MakeFile("old.tmp", 100, TimeSpan.FromDays(3));
        var service = Create(Rule(TimeSpan.FromDays(1)));
        var scan = await service.ScanAsync();
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow);

        var report = await service.CleanAsync(scan);

        Assert.True(File.Exists(file));
        Assert.Equal(1, report.Skipped);
    }

    [Fact]
    public async Task A_running_browser_blocks_its_cache()
    {
        MakeFile("cache.bin", 100, TimeSpan.FromDays(3));
        _processes.Running.Add("chrome");

        var scan = Assert.Single(await Create(Rule(TimeSpan.Zero, ["chrome"])).ScanAsync());

        Assert.True(scan.IsBlocked);
        Assert.Equal(0, scan.FileCount);
    }

    [Fact]
    public async Task Drive_roots_are_never_cleanup_roots()
    {
        var driveRoot = Path.GetPathRoot(_temp.Path)!;
        var rule = new CleanupRule("root", "Root", "Root", "Icon.Folder", [driveRoot], ["*"], TimeSpan.Zero, Recursive: false);

        var scan = Assert.Single(await Create(rule).ScanAsync());

        Assert.Equal(0, scan.FileCount);
    }

    [Fact]
    public void Inside_check_does_not_match_sibling_folders()
    {
        var root = Path.Combine(_temp.Path, "cache");
        Assert.True(CleanupService.IsInside(Path.Combine(root, "a", "b.txt"), root));
        Assert.False(CleanupService.IsInside(root + "-other" + Path.DirectorySeparatorChar + "x.txt", root));
    }

    [Fact]
    public async Task Large_file_scan_returns_the_biggest_files_first()
    {
        MakeFile("small.bin", 10, TimeSpan.Zero);
        MakeFile("medium.bin", 2000, TimeSpan.Zero);
        MakeFile(Path.Combine("deep", "big.bin"), 5000, TimeSpan.Zero);

        var files = await LargeFileScanner.ScanAsync(_temp.Path, minimumBytes: 1000, maxResults: 2);

        Assert.Equal(new[] { "big.bin", "medium.bin" }, files.Select(f => f.Name).ToArray());
    }
}

public class StartupModelTests
{
    [Fact]
    public void Approval_flags_follow_task_manager()
    {
        Assert.True(StartupApproval.IsEnabled(null));
        Assert.True(StartupApproval.IsEnabled([0x02, 0, 0, 0]));
        Assert.True(StartupApproval.IsEnabled([0x06, 0, 0, 0]));
        Assert.False(StartupApproval.IsEnabled([0x03, 0, 0, 0]));

        var now = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);
        Assert.False(StartupApproval.IsEnabled(StartupApproval.Create(false, now)));
        Assert.True(StartupApproval.IsEnabled(StartupApproval.Create(true, now)));
        Assert.Equal(12, StartupApproval.Create(false, now).Length);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --tray", "C:\\Program Files\\App\\app.exe")]
    [InlineData("C:\\Tools\\helper.exe /background", "C:\\Tools\\helper.exe")]
    [InlineData("", null)]
    public void Program_paths_are_extracted_from_commands(string command, string? expected)
        => Assert.Equal(expected, StartupCommand.ExtractPath(command));

    [Fact]
    public void Machine_wide_items_need_administrator_rights()
    {
        Assert.True(new StartupItem("A", "a.exe", StartupLocation.MachineRun, true, null, null).RequiresAdministrator);
        Assert.False(new StartupItem("B", "b.exe", StartupLocation.UserRun, true, null, null).RequiresAdministrator);
    }
}
