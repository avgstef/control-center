using System.Globalization;
using avgstef.Core.Collections;
using avgstef.Core.Configuration;
using avgstef.Core.Formatting;
using avgstef.Core.SystemInfo;

namespace avgstef.UnitTests.Core;

public class AppSettingsValidatorTests
{
    [Fact]
    public void Defaults_are_valid()
    {
        var settings = new AppSettings();
        Assert.Empty(AppSettingsValidator.Normalize(settings));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(60, 10)]
    public void Refresh_rate_is_clamped(int input, int expected)
    {
        var settings = new AppSettings { MonitoringRefreshSeconds = input };
        var issues = AppSettingsValidator.Normalize(settings);
        Assert.Single(issues);
        Assert.Equal(expected, settings.MonitoringRefreshSeconds);
    }

    [Fact]
    public void Undefined_enum_values_are_replaced()
    {
        var settings = new AppSettings { Accent = (AccentTheme)42, MinimumLogLevel = (DiagnosticLevel)99 };
        var issues = AppSettingsValidator.Normalize(settings);
        Assert.Equal(2, issues.Count);
        Assert.Equal(AccentTheme.Orange, settings.Accent);
        Assert.Equal(DiagnosticLevel.Information, settings.MinimumLogLevel);
    }

    [Fact]
    public void Newer_schema_is_reported_but_kept()
    {
        var settings = new AppSettings { SchemaVersion = AppSettings.CurrentSchemaVersion + 1 };
        var issues = AppSettingsValidator.Normalize(settings);
        Assert.Single(issues);
        Assert.Equal(AppSettings.CurrentSchemaVersion + 1, settings.SchemaVersion);
    }

    [Fact]
    public void Older_schemas_are_migrated_to_the_orange_default()
    {
        var settings = new AppSettings { SchemaVersion = 2, Accent = AccentTheme.Cyan };
        Assert.True(AppSettingsMigrator.Migrate(settings));
        Assert.Equal(AccentTheme.Orange, settings.Accent);
        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.False(AppSettingsMigrator.Migrate(settings));
    }

    [Fact]
    public void Default_accent_is_neon_orange()
        => Assert.Equal(AccentTheme.Orange, new AppSettings().Accent);

    [Fact]
    public void Retention_is_clamped()
    {
        var settings = new AppSettings { LogRetentionDays = 5000 };
        AppSettingsValidator.Normalize(settings);
        Assert.Equal(AppSettingsValidator.MaxRetentionDays, settings.LogRetentionDays);
    }

    [Fact]
    public void Clone_is_independent_and_compares_equal()
    {
        var original = new AppSettings { Accent = AccentTheme.Cyan };
        var copy = original.Clone();
        Assert.True(original.HasSameValues(copy));
        copy.EnableAnimations = !copy.EnableAnimations;
        Assert.False(original.HasSameValues(copy));
    }
}

public class FormatterTests
{
    [Theory]
    [InlineData(0d, "0 B")]
    [InlineData(512d, "512 B")]
    [InlineData(1536d, "1.5 KB")]
    [InlineData(1073741824d, "1.0 GB")]
    [InlineData(17179869184d, "16.0 GB")]
    public void Bytes_use_binary_units(double bytes, string expected)
        => Assert.Equal(expected, ByteFormatter.Format(bytes, 1, CultureInfo.InvariantCulture));

    [Fact]
    public void Rate_has_per_second_suffix()
        => Assert.Equal("2.0 MB/s", ByteFormatter.FormatRate(2 * 1024 * 1024, CultureInfo.InvariantCulture));

    [Fact]
    public void Invalid_numbers_are_shown_as_dash()
        => Assert.Equal("—", ByteFormatter.Format(double.NaN));

    [Theory]
    [InlineData(0, 0, 5, 9, "5m 9s")]
    [InlineData(0, 3, 4, 0, "3h 4m")]
    [InlineData(2, 1, 30, 0, "2d 1h 30m")]
    public void Uptime_is_compact(int days, int hours, int minutes, int seconds, string expected)
        => Assert.Equal(expected, DurationFormatter.FormatUptime(new TimeSpan(days, hours, minutes, seconds)));

    [Fact]
    public void Negative_uptime_is_zero()
        => Assert.Equal("0m 0s", DurationFormatter.FormatUptime(TimeSpan.FromSeconds(-10)));
}

public class RollingSeriesTests
{
    [Fact]
    public void Keeps_most_recent_values_in_order()
    {
        var series = new RollingSeries(3);
        foreach (var value in new double[] { 1, 2, 3, 4, 5 })
        {
            series.Add(value);
        }

        Assert.Equal(new double[] { 3, 4, 5 }, series.ToArray());
        Assert.Equal(3, series.Count);
    }

    [Fact]
    public void Partially_filled_series_returns_only_added_values()
    {
        var series = new RollingSeries(10);
        series.Add(7);
        series.Add(8);
        Assert.Equal(new double[] { 7, 8 }, series.ToArray());
    }

    [Fact]
    public void Capacity_must_be_positive()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new RollingSeries(0));
}

public class CalculatorTests
{
    [Fact]
    public void Cpu_usage_is_busy_time_over_total_time()
    {
        // Kernel time includes idle time: 100 kernel (60 idle) + 100 user = 200 total, 140 busy.
        var previous = new CpuTimes(Idle: 1000, Kernel: 2000, User: 3000);
        var current = new CpuTimes(Idle: 1060, Kernel: 2100, User: 3100);
        Assert.Equal(70, CpuUsageCalculator.Compute(previous, current)!.Value, precision: 6);
    }

    [Fact]
    public void Cpu_usage_is_null_when_no_time_passed_or_counters_go_back()
    {
        var times = new CpuTimes(10, 20, 30);
        Assert.Null(CpuUsageCalculator.Compute(times, times));
        Assert.Null(CpuUsageCalculator.Compute(new CpuTimes(100, 200, 300), times));
    }

    [Fact]
    public void Network_rate_divides_by_elapsed_seconds()
    {
        var previous = new NetworkCounters(1000, 500, Timestamp: 0);
        var current = new NetworkCounters(3000, 1500, Timestamp: 2000);
        var rate = NetworkRateCalculator.Compute(previous, current, timestampFrequency: 1000);
        Assert.NotNull(rate);
        Assert.Equal(1000, rate!.ReceivedBytesPerSecond);
        Assert.Equal(500, rate.SentBytesPerSecond);
    }

    [Fact]
    public void Network_rate_is_null_when_counters_reset()
    {
        var previous = new NetworkCounters(5000, 5000, 0);
        var current = new NetworkCounters(100, 100, 1000);
        Assert.Null(NetworkRateCalculator.Compute(previous, current, 1000));
    }
}

public class WindowsDetectionLogicTests
{
    [Theory]
    [InlineData("Windows 10 Pro", 26100, "Windows 11 Pro")]
    [InlineData("Windows 10 Pro", 19045, "Windows 10 Pro")]
    [InlineData("Windows 11 Home", 22631, "Windows 11 Home")]
    [InlineData("", 22000, "Windows 11")]
    [InlineData("", 19041, "Windows")]
    public void Product_name_follows_build_number(string registryName, int build, string expected)
        => Assert.Equal(expected, WindowsProductNameNormalizer.Normalize(registryName, build));

    [Theory]
    [InlineData(26100, CompatibilityLevel.Supported)]
    [InlineData(22000, CompatibilityLevel.Supported)]
    [InlineData(19045, CompatibilityLevel.Limited)]
    [InlineData(17763, CompatibilityLevel.Unsupported)]
    public void Compatibility_depends_on_build(int build, CompatibilityLevel expected)
    {
        var os = new OperatingSystemInfo("Windows", "Pro", "", build, 0, "X64");
        Assert.Equal(expected, WindowsCompatibility.Assess(os).Level);
    }

    [Fact]
    public void Build_label_includes_revision_when_known()
    {
        Assert.Equal("26100.2605", new OperatingSystemInfo("W", "E", "", 26100, 2605, "X64").BuildLabel);
        Assert.Equal("26100", new OperatingSystemInfo("W", "E", "", 26100, 0, "X64").BuildLabel);
    }
}

public class HealthEvaluatorTests
{
    [Fact]
    public void Healthy_when_memory_and_disks_are_fine()
    {
        var memory = new MemoryStatus(TotalBytes: 100, AvailableBytes: 50);
        var drives = new[] { new DriveSnapshot(@"C:\", "", "NTFS", 1000, 500) };
        var summary = HealthEvaluator.Evaluate(memory, drives);
        Assert.Equal(HealthLevel.Healthy, summary.Level);
        Assert.Empty(summary.Findings);
    }

    [Fact]
    public void Flags_high_memory_and_low_disk_space()
    {
        var memory = new MemoryStatus(TotalBytes: 100, AvailableBytes: 5);
        var drives = new[] { new DriveSnapshot(@"D:\", "", "NTFS", 1000, 50) };
        var summary = HealthEvaluator.Evaluate(memory, drives);
        Assert.Equal(HealthLevel.Attention, summary.Level);
        Assert.Equal(2, summary.Findings.Count);
        Assert.Contains(summary.Findings, f => f.Contains("D:", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_memory_reading_is_not_treated_as_a_problem()
        => Assert.Equal(HealthLevel.Healthy, HealthEvaluator.Evaluate(null, []).Level);
}
