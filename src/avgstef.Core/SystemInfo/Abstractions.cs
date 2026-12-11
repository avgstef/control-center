using avgstef.Core.Results;

namespace avgstef.Core.SystemInfo;

/// <summary>Read-only information about the computer. Implementations never modify the system.</summary>
public interface ISystemInfoProvider
{
    string MachineName { get; }

    OperatingSystemInfo GetOperatingSystem();

    ProcessorInfo GetProcessor();

    IReadOnlyList<DriveSnapshot> GetFixedDrives();

    TimeSpan GetUptime();

    bool IsProcessElevated();
}

/// <summary>Takes live performance readings. Each call is cheap enough to run every second.</summary>
public interface IPerformanceSource
{
    PerformanceSample Sample();
}

/// <summary>Built-in Windows tools avgstef can open for the user.</summary>
public enum SystemTool
{
    WindowsSettings,
    WindowsUpdateSettings,
    InstalledApps,
    TaskManager,
    DeviceManager,
    DiskCleanup,
    SystemRestore,
    SystemProtection,
    PersonalizationSettings,
    WindowsUpdateHistory,
    OptionalUpdates,
    StartupAppsSettings,
    StorageSettings,
    RecycleBin,
}

/// <summary>Opens Windows tools and folders. Opening is the only action; nothing is changed.</summary>
public interface IShellLauncher
{
    OperationResult Launch(SystemTool tool);

    OperationResult OpenFolder(string path);

    /// <summary>Opens an https or Microsoft Store link. Other schemes are refused.</summary>
    OperationResult OpenUri(string uri);

    /// <summary>Restarts Windows Explorer (taskbar and desktop) so Explorer settings take effect. Open windows close.</summary>
    OperationResult RestartExplorer();

    /// <summary>Opens a game launcher's own start link (steam://, com.epicgames.launcher://, uplay://, msxbox://). Other schemes are refused.</summary>
    OperationResult OpenGameLink(string uri) => OperationResult.Failure("Game links are not supported here.");

    /// <summary>Starts a program from its own folder, exactly like double-clicking it.</summary>
    OperationResult StartProgram(string executablePath) => OperationResult.Failure("Starting programs is not supported here.");
}
