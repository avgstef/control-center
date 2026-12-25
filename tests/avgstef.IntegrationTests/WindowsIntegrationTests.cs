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
        if (!os.ProductName.Contains("Server", StringComparison.Ordinal))
        {
            // Windows Server, which the build PC runs, shares the build numbers but not the name.
            Assert.Equal(os.BuildNumber >= 22000, os.ProductName.StartsWith("Windows 11", StringComparison.Ordinal));
        }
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
            avgstef.WindowsIntegration.Software.WinGetLocation.Find,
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
[Collection(WindowsTracing.Name)]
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

        var play = Assert.IsType<HomeViewModel>(shell.CurrentPage);
        Assert.False(string.IsNullOrWhiteSpace(play.EmptyTitle));
        Assert.Equal(25, shell.Modules.Count);

        shell.NavigateCommand.Execute("dashboard");
        var dashboard = Assert.IsType<DashboardViewModel>(shell.CurrentPage);
        Assert.NotEmpty(dashboard.Drives);
    }

    /// <summary>The new pages read the real Windows: its event logs, its sound, its network and its hardware. They change nothing.</summary>
    [Fact]
    public async Task Crashes_the_match_check_and_the_speed_check_read_real_windows()
    {
        var paths = AppPaths.ForRoot(_root);
        paths.EnsureDirectoriesExist();
        var levelSwitch = new LogLevelSwitch();
        using var fileLogger = new JsonLinesFileLoggerProvider(paths.LogDirectory, levelSwitch, TimeProvider.System);
        using var services = ServiceRegistration.Build(paths, levelSwitch, fileLogger, Dispatcher.CurrentDispatcher, includeWindows: false);

        // A program that ends with an error of its own is written into the log by Windows, and the page finds it there.
        using (var crash = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -Command \"[Environment]::FailFast('avgstef test')\"") { UseShellExecute = false, CreateNoWindow = true })!)
        {
            await crash.WaitForExitAsync();
        }

        var service = services.GetRequiredService<avgstef.Modules.Crashes.CrashService>();
        IReadOnlyList<avgstef.Modules.Crashes.ExplainedCrash> crashes = [];
        for (var i = 0; i < 15 && !crashes.Any(c => c.Crash.Program?.StartsWith("powershell", StringComparison.OrdinalIgnoreCase) == true); i++)
        {
            await Task.Delay(1000);
            crashes = await service.ReadAsync([]);
        }

        Assert.Contains(crashes, c => c.Crash.Program?.StartsWith("powershell", StringComparison.OrdinalIgnoreCase) == true);

        var facts = await services.GetRequiredService<avgstef.App.Services.MatchFactsReader>().ReadAsync();
        Assert.NotNull(facts.RestartWaiting);
        Assert.NotNull(facts.Received);
        Assert.True(facts.SystemDriveFree > 0);
        Assert.NotEmpty(avgstef.Core.Gaming.MatchCheck.Look(facts));

        var speed = avgstef.Core.Performance.LostPerformance.Look(await services.GetRequiredService<avgstef.App.Services.SpeedFactsReader>().ReadAsync());
        Assert.Contains(speed, f => f.Name == "Memory speed");

        Assert.NotNull(await new avgstef.App.Services.ProcessLoad().LargestAsync());
        Assert.NotNull(await services.GetRequiredService<avgstef.Modules.Changes.ChangeLedger>().ReadAsync());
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

/// <summary>
/// avgstef keeps one trace of Windows for the whole program. These tests share a process, so without this the match check of one
/// would read and end the trace of the other.
/// </summary>
internal static class WindowsTracing
{
    public const string Name = "Windows tracing";
}

/// <summary>The native parts against real Windows. They need administrator rights, which the build machine has.</summary>
[Collection(WindowsTracing.Name)]
public class PerformanceIntegrationTests
{
    [Fact]
    public async Task Frame_counter_sees_a_steady_program()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var trace = new avgstef.WindowsIntegration.Performance.SystemTrace(NullLogger<avgstef.WindowsIntegration.Performance.SystemTrace>.Instance);
        Assert.Null(trace.StartFrames());
        await Task.Delay(1500);
        var counter = new avgstef.Core.Performance.FrameCounter(60);
        await Task.Run(() => Assert.Equal(0, avgstef.WindowsIntegration.Performance.Native.avgstef_present_selftest(150, 20)));
        await Task.Delay(2500);
        counter.Add(trace.ReadFrames());
        var times = counter.FrameTimes(Environment.ProcessId, 60);
        Assert.InRange(times.Count, 140, 151);
        Assert.InRange(times.Average(), 19, 36);
    }

    [Fact]
    public async Task Traffic_is_counted_for_the_program_that_caused_it()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return;
        }

        using var trace = new avgstef.WindowsIntegration.Performance.SystemTrace(NullLogger<avgstef.WindowsIntegration.Performance.SystemTrace>.Instance);
        Assert.Null(trace.StartTraffic());
        await Task.Delay(1500);
        // Real internet traffic: Windows does not reliably report connections inside the same PC. A tag, so its size stays the same.
        using var http = new System.Net.Http.HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("avgstef-test");
        var file = await http.GetByteArrayAsync(new Uri("https://github.com/avgstef/control-center/archive/refs/tags/Release1.0.zip"));
        using var udp = new System.Net.Sockets.UdpClient();
        for (var i = 0; i < 100; i++)
        {
            await udp.SendAsync(new byte[1000], "1.1.1.1", 9);
        }

        // The events arrive in batches.
        var all = new List<avgstef.Core.Performance.TrafficRecord>();
        long Got() => all.Where(t => t.Process == Environment.ProcessId).Sum(t => t.Received);
        long Sent() => all.Where(t => t.Process == Environment.ProcessId).Sum(t => t.Sent);
        for (var i = 0; i < 30 && (Got() < file.Length || Sent() < 100_000); i++)
        {
            await Task.Delay(500);
            all.AddRange(trace.ReadTraffic());
        }

        Assert.InRange(Got(), file.Length, (file.Length * 1.3) + 200_000);
        Assert.InRange(Sent(), 100_000, 400_000);
    }

    [Fact]
    public async Task Graphics_test_runs_without_mistakes_on_the_software_renderer()
    {
        var test = new avgstef.WindowsIntegration.Performance.GraphicsStress(NullLogger<avgstef.WindowsIntegration.Performance.GraphicsStress>.Instance, software: true);
        var result = await test.RunAsync(TimeSpan.FromSeconds(4), null, CancellationToken.None);
        Assert.True(result.Passed, result.ToString());
        Assert.True(result.Score > 0);
        using var stop = new CancellationTokenSource(500);
        var stopped = await test.RunAsync(TimeSpan.FromSeconds(60), null, stop.Token);
        Assert.False(stopped.Completed);
    }

    [Fact]
    public void A_PC_without_a_graphics_card_is_no_problem()
    {
        using var card = new avgstef.WindowsIntegration.Performance.WindowsGraphicsCard(NullLogger<avgstef.WindowsIntegration.Performance.WindowsGraphicsCard>.Instance);
        _ = card.Limits;
        _ = card.Read();
        card.Reset();
        using var fans = new avgstef.WindowsIntegration.Performance.MotherboardFans(NullLogger<avgstef.WindowsIntegration.Performance.MotherboardFans>.Instance);
        Assert.False(fans.IsDriverInstalled);
        Assert.NotNull(fans.Open());
        Assert.Empty(fans.Read());
    }

    [Fact]
    public void Processor_settings_can_be_read()
    {
        var tuning = new avgstef.WindowsIntegration.Performance.ProcessorPower().Read();
        Assert.InRange(tuning.MaxState ?? -1, 1, 100);
    }

    [Fact]
    public void Active_adapter_is_found()
    {
        var adapter = new avgstef.WindowsIntegration.Gaming.WindowsDnsSwitcher(new avgstef.WindowsIntegration.Software.ProcessRunner()).Read();
        Assert.NotNull(adapter);
        Assert.NotEmpty(adapter.InUse);
    }
}

/// <summary>Writes only below its own test key in the current user's registry and removes it again.</summary>
public sealed class RegistryRoundTripTests : IDisposable
{
    private const string Root = @"Software\avgstef integration test";
    private readonly avgstef.WindowsIntegration.RegistryAccess.WindowsRegistryAccess _registry = new();

    public void Dispose() => Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Root, throwOnMissingSubKey: false);

    public static TheoryData<avgstef.Core.Optimization.RegistryValueType, object> Values => new()
    {
        { avgstef.Core.Optimization.RegistryValueType.DWord, -5 },
        { avgstef.Core.Optimization.RegistryValueType.QWord, 5_000_000_000L },
        { avgstef.Core.Optimization.RegistryValueType.String, "%SystemRoot% stays text" },
        { avgstef.Core.Optimization.RegistryValueType.ExpandString, @"%SystemRoot%\Temp" },
        { avgstef.Core.Optimization.RegistryValueType.MultiString, new[] { "one", "two" } },
        { avgstef.Core.Optimization.RegistryValueType.Binary, new byte[] { 0, 1, 255 } },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void Real_values_come_back_with_their_type(avgstef.Core.Optimization.RegistryValueType type, object value)
    {
        const avgstef.Core.Optimization.RegistryHive User = avgstef.Core.Optimization.RegistryHive.CurrentUser;
        _registry.Write(User, Root + @"\a\b", "v", type, value);

        var read = _registry.Read(User, Root + @"\a\b", "v");
        Assert.Equal(type, read.Type);
        Assert.Equal(value, read.Value);
        Assert.Equal(value, avgstef.Core.Optimization.RegistryValueFormat.Parse(type, avgstef.Core.Optimization.RegistryValueFormat.Store(read.Value)!));
    }

    [Fact]
    public void Only_empty_keys_are_removed()
    {
        const avgstef.Core.Optimization.RegistryHive User = avgstef.Core.Optimization.RegistryHive.CurrentUser;
        _registry.Write(User, Root + @"\a\b\c", "v", avgstef.Core.Optimization.RegistryValueType.DWord, 1);
        _registry.Write(User, Root + @"\a", "of another program", avgstef.Core.Optimization.RegistryValueType.DWord, 1);

        _registry.DeleteEmptyKeys(User, Root + @"\a\b\c", Root);
        Assert.True(_registry.Read(User, Root + @"\a\b\c", "v").ValueExists);

        _registry.DeleteValue(User, Root + @"\a\b\c", "v");
        _registry.DeleteEmptyKeys(User, Root + @"\a\b\c", Root);
        Assert.False(_registry.Read(User, Root + @"\a\b", string.Empty).KeyExists);
        Assert.True(_registry.Read(User, Root + @"\a", "of another program").ValueExists);
    }
}

public class ProtectedStartTests
{
    [Fact]
    public void WinGet_is_taken_from_its_protected_folder_when_avgstef_has_administrator_rights()
    {
        var path = avgstef.WindowsIntegration.Software.WinGetLocation.Find(asAdministrator: true);
        if (path is not null)
        {
            Assert.StartsWith(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps"), path, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(path));
        }
    }

    [Fact]
    public void The_desktop_starts_programs_for_avgstef()
    {
        if (System.Diagnostics.Process.GetProcessesByName("explorer").Length == 0)
        {
            return;
        }

        var before = System.Diagnostics.Process.GetProcessesByName("charmap").Select(p => p.Id).ToHashSet();
        avgstef.WindowsIntegration.Shell.NormalRights.Open(Path.Combine(Environment.SystemDirectory, "charmap.exe"));

        System.Diagnostics.Process? started = null;
        for (var i = 0; i < 50 && started is null; i++)
        {
            Thread.Sleep(200);
            started = System.Diagnostics.Process.GetProcessesByName("charmap").FirstOrDefault(p => !before.Contains(p.Id));
        }

        Assert.NotNull(started);
        started.Kill();
    }
}

public class ScheduledTaskTests
{
    [Theory]
    [InlineData(@"\Microsoft\Windows\avgstef does not exist")]
    [InlineData(@"\avgstef no such folder\No such task")]
    public async Task A_task_this_PC_does_not_have_is_skipped_and_no_error(string path)
    {
        var runner = new avgstef.WindowsIntegration.Optimization.WindowsSystemActionRunner(
            new avgstef.WindowsIntegration.Software.ProcessRunner(),
            NullLogger<avgstef.WindowsIntegration.Optimization.WindowsSystemActionRunner>.Instance);

        var state = await runner.ReadAsync(new(avgstef.Core.Optimization.SystemActionKind.ScheduledTask, path, "Disabled", "Enabled"));

        Assert.False(state.Available);
        Assert.Null(state.Error);
    }
}

/// <summary>avgstef runs once. Starting it again must reach the first one, also when that one sits in the notification area.</summary>
public class SecondStartTests
{
    [Fact]
    public void A_second_start_asks_the_first_one_to_show_itself()
    {
        var name = "avgstef.test." + Guid.NewGuid().ToString("N");
        using var asked = new ManualResetEventSlim();
        using var first = avgstef.App.Services.SingleInstance.Claim(name);
        Assert.NotNull(first);
        first.OpenRequested += (_, _) => asked.Set();

        // The lock belongs to a thread, so the second start needs its own.
        var refused = false;
        avgstef.App.Services.SingleInstance? second = null;
        var thread = new Thread(() => second = avgstef.App.Services.SingleInstance.Claim(name, notAllowed: () => refused = true));
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));

        Assert.False(refused);
        Assert.Null(second);
        Assert.True(asked.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void A_start_that_takes_over_waits_for_the_old_one()
    {
        var name = "avgstef.test." + Guid.NewGuid().ToString("N");
        var first = avgstef.App.Services.SingleInstance.Claim(name);
        Assert.NotNull(first);

        var got = false;
        var thread = new Thread(() =>
        {
            using var second = avgstef.App.Services.SingleInstance.Claim(name, takesOver: true);
            got = second is not null;
        });
        thread.Start();
        Thread.Sleep(3000);
        Assert.False(got);
        first.Dispose();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        Assert.True(got);
    }
}
