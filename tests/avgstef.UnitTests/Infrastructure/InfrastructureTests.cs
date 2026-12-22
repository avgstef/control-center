using System.Text.Json;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Modules;
using avgstef.Core.Notifications;
using avgstef.Infrastructure.Activity;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Logging;
using avgstef.Infrastructure.Notifications;
using avgstef.Modules;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.SystemInfo;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.Infrastructure;

public sealed class JsonSettingsServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 19, 0, 0, TimeSpan.Zero));

    public JsonSettingsServiceTests()
    {
        _paths = AppPaths.ForRoot(_temp.Path);
    }

    public void Dispose() => _temp.Dispose();

    private JsonSettingsService CreateService() => new(_paths, NullLogger<JsonSettingsService>.Instance, _time);

    [Fact]
    public async Task Missing_file_creates_defaults_on_disk()
    {
        using var service = CreateService();
        var result = await service.LoadAsync();

        Assert.Equal(SettingsLoadOutcome.CreatedDefaults, result.Outcome);
        Assert.True(File.Exists(_paths.SettingsFilePath));
        Assert.True(new AppSettings().HasSameValues(service.Current));
    }

    [Fact]
    public async Task Saved_settings_round_trip_through_a_new_instance()
    {
        using (var service = CreateService())
        {
            await service.LoadAsync();
            var settings = service.Current;
            settings.Accent = AccentTheme.Cyan;
            settings.MonitoringRefreshSeconds = 5;
            settings.EnableAnimations = false;
            await service.SaveAsync(settings);
        }

        using var reloaded = CreateService();
        var result = await reloaded.LoadAsync();

        Assert.Equal(SettingsLoadOutcome.Loaded, result.Outcome);
        Assert.Equal(AccentTheme.Cyan, reloaded.Current.Accent);
        Assert.Equal(5, reloaded.Current.MonitoringRefreshSeconds);
        Assert.False(reloaded.Current.EnableAnimations);
    }

    [Fact]
    public async Task Enums_are_written_as_readable_strings()
    {
        using var service = CreateService();
        await service.LoadAsync();
        var settings = service.Current;
        settings.Accent = AccentTheme.Cyan;
        await service.SaveAsync(settings);

        var json = await File.ReadAllTextAsync(_paths.SettingsFilePath);
        Assert.Contains("\"accent\": \"Cyan\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Corrupt_file_is_backed_up_and_replaced_with_defaults()
    {
        _paths.EnsureDirectoriesExist();
        await File.WriteAllTextAsync(_paths.SettingsFilePath, "{ this is not json");

        using var service = CreateService();
        var result = await service.LoadAsync();

        Assert.Equal(SettingsLoadOutcome.RecoveredFromCorruptFile, result.Outcome);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        Assert.Equal("{ this is not json", await File.ReadAllTextAsync(result.BackupPath!));
        Assert.True(new AppSettings().HasSameValues(service.Current));
    }

    [Fact]
    public async Task Out_of_range_values_are_corrected_and_persisted()
    {
        _paths.EnsureDirectoriesExist();
        await File.WriteAllTextAsync(_paths.SettingsFilePath, """{ "schemaVersion": 1, "monitoringRefreshSeconds": 500 }""");

        using var service = CreateService();
        var result = await service.LoadAsync();

        Assert.Equal(SettingsLoadOutcome.LoadedWithCorrections, result.Outcome);
        Assert.Equal(AppSettingsValidator.MaxRefreshSeconds, service.Current.MonitoringRefreshSeconds);

        using var reloaded = CreateService();
        Assert.Equal(SettingsLoadOutcome.Loaded, (await reloaded.LoadAsync()).Outcome);
    }

    [Fact]
    public async Task Missing_properties_take_their_defaults()
    {
        _paths.EnsureDirectoriesExist();
        await File.WriteAllTextAsync(_paths.SettingsFilePath, """{ "accent": "Cyan" }""");

        using var service = CreateService();
        await service.LoadAsync();

        Assert.Equal(AccentTheme.Cyan, service.Current.Accent);
        Assert.Equal(new AppSettings().MonitoringRefreshSeconds, service.Current.MonitoringRefreshSeconds);
    }

    [Fact]
    public async Task Older_schema_file_is_upgraded_once_to_the_orange_default()
    {
        _paths.EnsureDirectoriesExist();
        await File.WriteAllTextAsync(_paths.SettingsFilePath, """{ "schemaVersion": 2, "accent": "Cyan" }""");

        using var service = CreateService();
        Assert.Equal(SettingsLoadOutcome.Loaded, (await service.LoadAsync()).Outcome);
        Assert.Equal(AccentTheme.Orange, service.Current.Accent);
        Assert.Contains("\"schemaVersion\": 3", await File.ReadAllTextAsync(_paths.SettingsFilePath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_raises_SettingsChanged_with_a_copy()
    {
        using var service = CreateService();
        await service.LoadAsync();
        AppSettings? received = null;
        service.SettingsChanged += (_, s) => received = s;

        var settings = service.Current;
        settings.ShowInformationalNotifications = false;
        await service.SaveAsync(settings);

        Assert.NotNull(received);
        Assert.False(received!.ShowInformationalNotifications);
    }

    [Fact]
    public async Task Current_returns_a_copy()
    {
        using var service = CreateService();
        await service.LoadAsync();
        service.Current.Accent = AccentTheme.Cyan;
        Assert.Equal(AccentTheme.Orange, service.Current.Accent);
    }
}

public sealed class JsonLinesFileLoggerTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Writes_one_json_object_per_line_with_properties()
    {
        var levelSwitch = new LogLevelSwitch { MinimumLevel = LogLevel.Information };
        string path;
        using (var provider = new JsonLinesFileLoggerProvider(_temp.Path, levelSwitch, _time))
        {
            var logger = provider.CreateLogger("Test.Category");
            logger.LogInformation("Loaded {Count} items from {Source}", 3, "disk");
            logger.LogError(new InvalidOperationException("boom"), "Failed");
            path = provider.GetLogFilePath(new DateOnly(2026, 12, 10));
        }

        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);

        using var first = JsonDocument.Parse(lines[0]);
        Assert.Equal("Information", first.RootElement.GetProperty("level").GetString());
        Assert.Equal("Test.Category", first.RootElement.GetProperty("category").GetString());
        Assert.Equal("Loaded 3 items from disk", first.RootElement.GetProperty("message").GetString());
        Assert.Equal("Loaded {Count} items from {Source}", first.RootElement.GetProperty("template").GetString());
        Assert.Equal(3, first.RootElement.GetProperty("properties").GetProperty("Count").GetInt32());

        using var second = JsonDocument.Parse(lines[1]);
        Assert.Equal("boom", second.RootElement.GetProperty("exception").GetProperty("message").GetString());
    }

    [Fact]
    public void Respects_the_level_switch_at_runtime()
    {
        var levelSwitch = new LogLevelSwitch { MinimumLevel = LogLevel.Warning };
        string path;
        using (var provider = new JsonLinesFileLoggerProvider(_temp.Path, levelSwitch, _time))
        {
            var logger = provider.CreateLogger("Test");
            logger.LogInformation("hidden");
            levelSwitch.MinimumLevel = LogLevel.Debug;
            logger.LogDebug("visible");
            path = provider.GetLogFilePath(new DateOnly(2026, 12, 10));
        }

        var lines = File.ReadAllLines(path);
        Assert.Single(lines);
        Assert.Contains("visible", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Expired_logs_are_deleted_and_recent_ones_kept()
    {
        var old = Path.Combine(_temp.Path, "avgstef-20250101.log");
        var recent = Path.Combine(_temp.Path, "avgstef-20261209.log");
        var unrelated = Path.Combine(_temp.Path, "other.log");
        File.WriteAllText(old, "x");
        File.WriteAllText(recent, "x");
        File.WriteAllText(unrelated, "x");
        var now = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        File.SetLastWriteTimeUtc(old, now.UtcDateTime.AddDays(-30));
        File.SetLastWriteTimeUtc(recent, now.UtcDateTime.AddDays(-1));
        File.SetLastWriteTimeUtc(unrelated, now.UtcDateTime.AddDays(-30));

        var deleted = LogFileMaintenance.DeleteExpiredLogs(_temp.Path, 14, now);

        Assert.Equal(1, deleted);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(unrelated));
    }

    [Theory]
    [InlineData(DiagnosticLevel.Debug, LogLevel.Debug)]
    [InlineData(DiagnosticLevel.Error, LogLevel.Error)]
    public void Diagnostic_levels_map_to_log_levels(DiagnosticLevel level, LogLevel expected)
        => Assert.Equal(expected, LogLevelSwitch.FromDiagnosticLevel(level));
}

public class ActivityAndNotificationTests
{
    [Fact]
    public void Activity_log_returns_newest_first_and_is_bounded()
    {
        var log = new InMemoryActivityLog(NullLogger<InMemoryActivityLog>.Instance, TimeProvider.System);
        for (var i = 0; i < InMemoryActivityLog.Capacity + 5; i++)
        {
            log.Record(ActivitySeverity.Info, $"Entry {i}");
        }

        var recent = log.GetRecent(int.MaxValue);
        Assert.Equal(InMemoryActivityLog.Capacity, recent.Count);
        Assert.Equal($"Entry {InMemoryActivityLog.Capacity + 4}", recent[0].Title);
    }

    [Fact]
    public void Informational_notifications_respect_the_preference_but_errors_do_not()
    {
        var settings = new FakeSettingsService();
        settings.SetCurrent(new AppSettings { ShowInformationalNotifications = false });
        var service = new NotificationService(settings, NullLogger<NotificationService>.Instance, TimeProvider.System);
        var received = new List<AppNotification>();
        service.NotificationPosted += (_, n) => received.Add(n);

        service.Post(NotificationSeverity.Info, "info", "hidden");
        service.Post(NotificationSeverity.Success, "success", "hidden");
        service.Post(NotificationSeverity.Error, "error", "shown");

        var only = Assert.Single(received);
        Assert.Equal(NotificationSeverity.Error, only.Severity);
    }
}

public class ModuleCatalogTests
{
    private readonly ModuleCatalog _catalog = new();

    [Fact]
    public void Ids_are_unique_and_every_module_has_an_icon()
    {
        Assert.Equal(_catalog.Modules.Count, _catalog.Modules.Select(m => m.Id).Distinct().Count());
        Assert.All(_catalog.Modules, m => Assert.StartsWith("Icon.", m.IconKey, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_module_is_implemented_and_available()
    {
        Assert.All(_catalog.Modules, m => Assert.True(m.IsAvailable, m.Id));
        Assert.Equal(18, _catalog.Modules.Count);
    }

    [Fact]
    public void Search_matches_titles_and_keywords_case_insensitively()
    {
        Assert.Contains(_catalog.Search("WINGET"), m => m.Id == ModuleIds.Software);
        Assert.Equal(ModuleIds.Settings, _catalog.Search("sett")[0].Id);
        Assert.Empty(_catalog.Search("   "));
        Assert.Empty(_catalog.Search("zzzz-not-a-module"));
    }

    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        var module = _catalog.Modules[0];
        Assert.Throws<ArgumentException>(() => new ModuleCatalog([module, module]));
    }

    [Fact]
    public void Find_is_case_insensitive_and_null_safe()
    {
        Assert.NotNull(_catalog.Find("DASHBOARD"));
        Assert.Null(_catalog.Find("missing"));
    }
}

public class BatteryStatusMapperTests
{
    [Fact]
    public void No_system_battery_flag_means_not_present()
        => Assert.Equal(BatteryPresence.NotPresent, BatteryStatusMapper.Map(1, 128, 255).Presence);

    [Fact]
    public void Unknown_flag_means_unknown()
        => Assert.Equal(BatteryPresence.Unknown, BatteryStatusMapper.Map(255, 255, 255).Presence);

    [Fact]
    public void Charging_laptop_is_reported_with_percentage()
    {
        var status = BatteryStatusMapper.Map(acLineStatus: 1, batteryFlag: 8, batteryLifePercent: 76);
        Assert.Equal(BatteryPresence.Present, status.Presence);
        Assert.Equal(76, status.ChargePercent);
        Assert.True(status.IsCharging);
        Assert.True(status.IsOnAcPower);
    }

    [Fact]
    public void Unknown_percentage_is_null_not_255()
        => Assert.Null(BatteryStatusMapper.Map(0, 1, 255).ChargePercent);
}

public class AppIconProviderTests
{
    [Fact]
    public void Declared_icons_are_ranked_and_svg_or_mask_icons_skipped()
    {
        const string html = """
            <html><head>
            <link rel="icon" href="/favicon-32.png" sizes="32x32">
            <link rel="apple-touch-icon" href="https://cdn.example.com/touch.png">
            <link rel="mask-icon" href="/mask.svg" color="#000">
            <link rel="icon" type="image/svg+xml" href="/icon.svg">
            <link rel="icon" href="http://insecure.example.com/x.png">
            <link rel="stylesheet" href="/site.css">
            </head></html>
            """;

        var links = avgstef.Infrastructure.Software.WebAppIconProvider.ParseIconLinks(html, new Uri("https://example.com/app/"));

        Assert.Equal("https://cdn.example.com/touch.png", links[0].ToString());
        Assert.Equal("https://example.com/favicon-32.png", links[1].ToString());
        Assert.DoesNotContain(links, l => l.ToString().EndsWith(".svg", StringComparison.Ordinal) || l.Scheme == "http");
        Assert.Equal("https://example.com/favicon.ico", links[^1].ToString());
    }

    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, ".png")]
    [InlineData(new byte[] { 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x10, 0x10 }, ".ico")]
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67, 0x20, 0x78, 0x6D, 0x6C }, null)]
    public void Only_supported_raster_images_are_accepted(byte[] bytes, string? expected)
        => Assert.Equal(expected, avgstef.Infrastructure.Software.WebAppIconProvider.DetectImageExtension(bytes));
}
