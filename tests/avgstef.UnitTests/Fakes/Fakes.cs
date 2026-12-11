using avgstef.App.Services;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;

namespace avgstef.UnitTests.Fakes;

public sealed class FixedTimeProvider : TimeProvider
{
    public FixedTimeProvider(DateTimeOffset now) => Now = now;

    public DateTimeOffset Now { get; set; }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
}

public sealed class ImmediateDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

public sealed class FakeSystemInfoProvider : ISystemInfoProvider
{
    public string MachineName { get; set; } = "TEST-PC";

    public OperatingSystemInfo OperatingSystem { get; set; } =
        new("Windows 11 Pro", "Professional", "24H2", 26100, 2605, "X64");

    public ProcessorInfo Processor { get; set; } = new("Test CPU 9000", 16);

    public List<DriveSnapshot> Drives { get; } = [new(@"C:\", "System", "NTFS", 1_000_000_000_000, 400_000_000_000)];

    public TimeSpan Uptime { get; set; } = TimeSpan.FromHours(5);

    public bool Elevated { get; set; }

    public OperatingSystemInfo GetOperatingSystem() => OperatingSystem;

    public ProcessorInfo GetProcessor() => Processor;

    public IReadOnlyList<DriveSnapshot> GetFixedDrives() => Drives.ToList();

    public TimeSpan GetUptime() => Uptime;

    public bool IsProcessElevated() => Elevated;
}

public sealed class FakePerformanceSource : IPerformanceSource
{
    public Queue<PerformanceSample> Samples { get; } = new();

    public PerformanceSample Sample() => Samples.Count > 0
        ? Samples.Dequeue()
        : new PerformanceSample(DateTimeOffset.Now, null, null, null, BatteryStatus.UnknownStatus);
}

public sealed class FakeInventoryProvider : IHardwareInventoryProvider
{
    public int Calls { get; private set; }

    public Exception? Failure { get; set; }

    public HardwareInventory Inventory { get; set; } = new(
        new ProcessorDetail("Test CPU 9000", "TestCorp", 8, 16, 4200, 8192, 32768),
        [new GraphicsAdapter("Test GPU 4090", "32.0.1", new DateTime(2026, 5, 1), 24UL * 1024 * 1024 * 1024, false, "2560 × 1440 @ 165 Hz")],
        [new MemoryModule("DIMM A1", 16UL * 1024 * 1024 * 1024, 6000, "TestMem", "TM-16G")],
        [new PhysicalDiskInfo("Test NVMe 2TB", DiskMediaType.Ssd, "NVMe", 2_000_000_000_000, DiskHealth.Healthy)],
        new SystemIdentity("TestBoard", "Model X", "F12", new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), null),
        [],
        new DateTimeOffset(2026, 12, 10, 20, 0, 0, TimeSpan.Zero));

    public Task<HardwareInventory> CollectAsync(CancellationToken cancellationToken = default)
    {
        Calls++;
        return Failure is null ? Task.FromResult(Inventory) : Task.FromException<HardwareInventory>(Failure);
    }
}

public sealed class FakeShellLauncher : IShellLauncher
{
    public List<SystemTool> Launched { get; } = [];

    public List<string> OpenedFolders { get; } = [];

    public OperationResult NextResult { get; set; } = OperationResult.Success("Opened.");

    public OperationResult Launch(SystemTool tool)
    {
        Launched.Add(tool);
        return NextResult;
    }

    public OperationResult OpenFolder(string path)
    {
        OpenedFolders.Add(path);
        return NextResult;
    }

    public List<string> OpenedUris { get; } = [];

    public OperationResult OpenUri(string uri)
    {
        OpenedUris.Add(uri);
        return NextResult;
    }

    public int ExplorerRestarts { get; private set; }

    public OperationResult RestartExplorer()
    {
        ExplorerRestarts++;
        return NextResult;
    }
}

public sealed class FakeSettingsService : ISettingsService
{
    private AppSettings _current = new();

    public event EventHandler<AppSettings>? SettingsChanged;

    public AppSettings Current => _current.Clone();

    public string SettingsFilePath => @"C:\fake\settings.json";

    public int SaveCount { get; private set; }

    public Exception? SaveException { get; set; }

    public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new SettingsLoadResult(SettingsLoadOutcome.Loaded, [], null));

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (SaveException is not null)
        {
            return Task.FromException(SaveException);
        }

        _current = settings.Clone();
        SaveCount++;
        SettingsChanged?.Invoke(this, settings.Clone());
        return Task.CompletedTask;
    }

    public void SetCurrent(AppSettings settings) => _current = settings.Clone();
}

public sealed class RecordingNotificationService : INotificationService
{
    public event EventHandler<AppNotification>? NotificationPosted;

    public List<AppNotification> Posted { get; } = [];

    public void Post(NotificationSeverity severity, string title, string message)
    {
        var notification = new AppNotification(Guid.NewGuid(), DateTimeOffset.Now, severity, title, message);
        Posted.Add(notification);
        NotificationPosted?.Invoke(this, notification);
    }
}

public sealed class RecordingActivityLog : IActivityLog
{
    public event EventHandler<ActivityEntry>? EntryRecorded;

    public List<ActivityEntry> Entries { get; } = [];

    public void Record(ActivitySeverity severity, string title, string? detail = null)
    {
        var entry = new ActivityEntry(DateTimeOffset.Now, severity, title, detail);
        Entries.Add(entry);
        EntryRecorded?.Invoke(this, entry);
    }

    public IReadOnlyList<ActivityEntry> GetRecent(int maxCount) => Entries.AsEnumerable().Reverse().Take(maxCount).ToList();
}

public sealed class FakeAppPaths : IAppPaths
{
    public FakeAppPaths(string root)
    {
        ConfigurationDirectory = Path.Combine(root, "config");
        ApplicationDataDirectory = Path.Combine(root, "data");
        LogDirectory = Path.Combine(ConfigurationDirectory, "logs");
        SettingsFilePath = Path.Combine(ConfigurationDirectory, "settings.json");
    }

    public string ConfigurationDirectory { get; }

    public string ApplicationDataDirectory { get; }

    public string LogDirectory { get; }

    public string SettingsFilePath { get; }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(ConfigurationDirectory);
        Directory.CreateDirectory(ApplicationDataDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}

/// <summary>A unique temporary folder that is deleted when the test finishes.</summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "avgstef-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
