using System.Windows.Threading;
using avgstef.App.Composition;
using avgstef.App.ViewModels;
using avgstef.Core.Configuration;
using avgstef.Core.SystemInfo;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Logging;
using avgstef.WindowsIntegration.SystemInfo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.IntegrationTests;

/// <summary>Reads real system information. Nothing is modified.</summary>
public class WindowsSystemInfoProviderTests
{
    private readonly WindowsSystemInfoProvider _provider = new(NullLogger<WindowsSystemInfoProvider>.Instance);

    [Fact]
    public void Detects_windows_version()
    {
        var os = _provider.GetOperatingSystem();
        Assert.StartsWith("Windows", os.ProductName, StringComparison.Ordinal);
        Assert.True(os.BuildNumber > 10000, $"Unexpected build number {os.BuildNumber}");
        Assert.False(string.IsNullOrWhiteSpace(os.Architecture));
        Assert.Equal(os.BuildNumber >= 22000, os.ProductName.StartsWith("Windows 11", StringComparison.Ordinal));
    }

    [Fact]
    public void Detects_processor()
    {
        var cpu = _provider.GetProcessor();
        Assert.False(string.IsNullOrWhiteSpace(cpu.Name));
        Assert.True(cpu.LogicalProcessorCount >= 1);
    }

    [Fact]
    public void Detects_at_least_the_system_drive()
    {
        var drives = _provider.GetFixedDrives();
        Assert.NotEmpty(drives);
        Assert.All(drives, d => Assert.True(d.TotalBytes > 0 && d.FreeBytes >= 0 && d.FreeBytes <= d.TotalBytes));
    }

    [Fact]
    public void Reports_uptime_and_elevation_without_throwing()
    {
        Assert.True(_provider.GetUptime() > TimeSpan.Zero);
        _ = _provider.IsProcessElevated();
    }
}

/// <summary>Reads the real hardware inventory through WMI. Nothing is modified.</summary>
public class WindowsHardwareInventoryProviderTests
{
    [Fact]
    public async Task Collects_processor_memory_and_disks()
    {
        var provider = new WindowsHardwareInventoryProvider(
            new WindowsSystemInfoProvider(NullLogger<WindowsSystemInfoProvider>.Instance),
            NullLogger<WindowsHardwareInventoryProvider>.Instance,
            TimeProvider.System);

        var inventory = await provider.CollectAsync();

        Assert.False(string.IsNullOrWhiteSpace(inventory.Processor.Name));
        Assert.True(inventory.Processor.LogicalProcessors >= 1);
        Assert.NotEmpty(inventory.Disks);
        Assert.All(inventory.MemoryModules, m => Assert.True(m.CapacityBytes > 0));
        Assert.Empty(inventory.Warnings);
    }
}

/// <summary>Reads (never changes) software through the real WinGet, when it is installed.</summary>
public class WinGetIntegrationTests
{
    [Fact]
    public async Task Lists_installed_software_when_winget_is_present()
    {
        var client = new avgstef.WindowsIntegration.Software.WinGetClient(
            new avgstef.WindowsIntegration.Software.ProcessRunner(),
            NullLogger<avgstef.WindowsIntegration.Software.WinGetClient>.Instance);

        if (await client.GetVersionAsync() is null)
        {
            return; // WinGet is not installed on this machine; nothing to check.
        }

        var installed = await client.ListInstalledAsync();
        Assert.NotEmpty(installed);
        Assert.All(installed, p => Assert.False(string.IsNullOrWhiteSpace(p.Id)));
    }
}

/// <summary>Reads (never writes) real tweak state and Store apps.</summary>
public class OptimizationReadOnlyTests
{
    [Fact]
    public void Real_registry_state_can_be_read_for_every_tweak()
    {
        var registry = new avgstef.WindowsIntegration.RegistryAccess.WindowsRegistryAccess();
        foreach (var change in avgstef.Modules.Optimization.TweakCatalog.All.SelectMany(t => t.Changes))
        {
            _ = registry.Read(change.Hive, change.KeyPath, change.ValueName);
        }
    }

    [Fact]
    public async Task Store_apps_can_be_listed()
    {
        var manager = new avgstef.WindowsIntegration.Software.PowerShellAppxManager(
            new avgstef.WindowsIntegration.Software.ProcessRunner(),
            NullLogger<avgstef.WindowsIntegration.Software.PowerShellAppxManager>.Instance);

        var packages = await manager.GetInstalledAsync();

        Assert.NotEmpty(packages);
        Assert.Contains(packages, p => p.IsFramework);
    }
}

public class WindowsPerformanceSourceTests
{
    [Fact]
    public async Task Second_sample_contains_real_cpu_and_memory_readings()
    {
        var source = new WindowsPerformanceSource(NullLogger<WindowsPerformanceSource>.Instance, TimeProvider.System);

        var first = source.Sample();
        Assert.Null(first.CpuUsagePercent); // No baseline yet: avgstef does not guess.

        await Task.Delay(500);
        var second = source.Sample();

        Assert.NotNull(second.CpuUsagePercent);
        Assert.InRange(second.CpuUsagePercent!.Value, 0, 100);
        Assert.NotNull(second.Memory);
        Assert.True(second.Memory!.TotalBytes > 0);
        Assert.InRange(second.Memory.UsagePercent, 0, 100);
        Assert.True(Enum.IsDefined(second.Battery.Presence));
    }
}

/// <summary>Builds the real dependency-injection container, as the application does at startup.</summary>
public sealed class CompositionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "avgstef-it-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task Container_builds_and_shell_starts_on_home()
    {
        var paths = AppPaths.ForRoot(_root);
        paths.EnsureDirectoriesExist();
        var levelSwitch = new LogLevelSwitch();
        using var fileLogger = new JsonLinesFileLoggerProvider(paths.LogDirectory, levelSwitch, TimeProvider.System);

        // ValidateOnBuild checks that every registered service can be constructed.
        using var services = ServiceRegistration.Build(paths, levelSwitch, fileLogger, Dispatcher.CurrentDispatcher, includeWindows: false);

        var settings = services.GetRequiredService<ISettingsService>();
        var result = await settings.LoadAsync();
        Assert.Equal(SettingsLoadOutcome.CreatedDefaults, result.Outcome);
        Assert.True(File.Exists(paths.SettingsFilePath));

        var shell = services.GetRequiredService<ShellViewModel>();
        shell.Initialize();

        var home = Assert.IsType<HomeViewModel>(shell.CurrentPage);
        Assert.False(string.IsNullOrWhiteSpace(home.WindowsLabel));
        Assert.NotEqual("n/a", home.DiskText);
        Assert.Equal(12, shell.Modules.Count);

        shell.NavigateCommand.Execute("dashboard");
        var dashboard = Assert.IsType<DashboardViewModel>(shell.CurrentPage);
        Assert.NotEmpty(dashboard.Drives);
    }

    [Fact]
    public async Task Logs_are_written_to_the_log_directory()
    {
        var paths = AppPaths.ForRoot(_root);
        paths.EnsureDirectoriesExist();
        var levelSwitch = new LogLevelSwitch();
        var fileLogger = new JsonLinesFileLoggerProvider(paths.LogDirectory, levelSwitch, TimeProvider.System);

        using (var services = ServiceRegistration.Build(paths, levelSwitch, fileLogger, Dispatcher.CurrentDispatcher, includeWindows: false))
        {
            await services.GetRequiredService<ISettingsService>().LoadAsync();
        }

        fileLogger.Dispose();
        var logFiles = Directory.GetFiles(paths.LogDirectory, "avgstef-*.log");
        var log = Assert.Single(logFiles);
        Assert.Contains("Created default settings", await File.ReadAllTextAsync(log), StringComparison.Ordinal);
    }

    [Fact]
    public void Compatibility_assessment_runs_on_this_machine()
    {
        var provider = new WindowsSystemInfoProvider(NullLogger<WindowsSystemInfoProvider>.Instance);
        var assessment = WindowsCompatibility.Assess(provider.GetOperatingSystem());
        Assert.False(string.IsNullOrWhiteSpace(assessment.Summary));
    }
}
