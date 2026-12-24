using System.IO;
using avgstef.App.Services;
using avgstef.Core.Debloat;
using avgstef.Core.Drivers;
using avgstef.Core.Gaming;
using avgstef.Core.Maintenance;
using avgstef.Core.Optimization;
using avgstef.Core.Personalization;
using avgstef.Core.Recovery;
using avgstef.Core.Results;
using avgstef.Core.Software;
using avgstef.Core.SystemInfo;
using avgstef.Core.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace avgstef.App.Demo;

/// <summary>
/// An ordinary gaming PC for the films, because the machine that films is a server without games, drivers or apps. The pages
/// and everything behind them are the real ones; only what they read about the PC comes from here, and what they change is
/// kept in memory. Not part of the avgstef that people download.
/// </summary>
internal static class FilmPc
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<ISystemInfoProvider, FilmSystem>();
        services.AddSingleton<IHardwareInventoryProvider, FilmInventory>();
        services.AddSingleton<IRegistryAccess, FilmRegistry>();
        services.AddSingleton<ISystemActionRunner, FilmActions>();
        services.AddSingleton<IDriverInventory, FilmDrivers>();
        services.AddSingleton<IRecycleBin, FilmRecycleBin>();
        services.AddSingleton<IStartupManager, FilmStartup>();
        services.AddSingleton<IWinGetClient, FilmWinGet>();
        services.AddSingleton<IWindowsUpdateClient, FilmWindowsUpdate>();
        services.AddSingleton<IRestorePointService, FilmRestorePoints>();
        services.AddSingleton<IAppxManager, FilmStoreApps>();
        services.AddSingleton<INetworkProbe, FilmProbe>();
        services.AddSingleton<IGamepadReader, FilmGamepad>();
        services.AddSingleton<IFileDialogService, FilmFiles>();
        services.AddSingleton<ISettingsBroadcaster, FilmBroadcaster>();
        services.AddSingleton<IWallpaperService, FilmWallpaper>();
    }
}

internal sealed class FilmSystem : ISystemInfoProvider
{
    private const long Gigabyte = 1L << 30;

    public string MachineName => "GAMING-PC";

    public OperatingSystemInfo GetOperatingSystem() => new("Windows 11 Pro", "Professional", "25H2", 26200, 7462, "x64");

    public ProcessorInfo GetProcessor() => new("AMD Ryzen 7 5800X3D 8-Core Processor", 16);

    public IReadOnlyList<DriveSnapshot> GetFixedDrives() =>
    [
        new(@"C:\", "Windows", "NTFS", 931 * Gigabyte, 212 * Gigabyte),
        new(@"D:\", "Games", "NTFS", 1863 * Gigabyte, 645 * Gigabyte),
    ];

    public TimeSpan GetUptime() => new(3, 42, 0);

    public bool IsProcessElevated() => true;
}

internal sealed class FilmInventory : IHardwareInventoryProvider
{
    public Task<HardwareInventory> CollectAsync(CancellationToken cancellationToken = default)
    {
        const ulong gigabyte = 1UL << 30;
        var inventory = new HardwareInventory(
            new ProcessorDetail("AMD Ryzen 7 5800X3D 8-Core Processor", "AuthenticAMD", 8, 16, 3400, 4096, 98304),
            [new GraphicsAdapter("NVIDIA GeForce RTX 4070", "32.0.15.9144", new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc), 12 * gigabyte, false, "2560 × 1440 at 165 Hz")],
            [
                new MemoryModule("DIMM A2", 16 * gigabyte, 2133, "Corsair", "CMK32GX4M2D3600C18", 3600, "Channel A"),
                new MemoryModule("DIMM B2", 16 * gigabyte, 2133, "Corsair", "CMK32GX4M2D3600C18", 3600, "Channel B"),
            ],
            [
                new PhysicalDiskInfo("Samsung SSD 980 PRO 1TB", DiskMediaType.Ssd, "NVMe", 1_000_204_886_016, DiskHealth.Healthy, new DiskReliability(41, 4, 5210, 0)),
                new PhysicalDiskInfo("WD_BLACK SN770 2TB", DiskMediaType.Ssd, "NVMe", 2_000_398_934_016, DiskHealth.Healthy, new DiskReliability(38, 2, 2904, 0)),
            ],
            new SystemIdentity("ASUS", "ROG STRIX B550-F GAMING", "3607", Film.Now.AddDays(-410), Film.Now.AddHours(-4)),
            [],
            Film.Now);
        return Task.FromResult(inventory);
    }
}

/// <summary>Reads the real registry and keeps every change in memory.</summary>
internal sealed class FilmRegistry : IRegistryAccess
{
    private readonly WindowsIntegration.RegistryAccess.WindowsRegistryAccess _real = new();
    private readonly Dictionary<string, RegistryReadResult> _changed = new(StringComparer.OrdinalIgnoreCase);

    public RegistryReadResult Read(RegistryHive hive, string keyPath, string valueName)
    {
        lock (_changed)
        {
            return _changed.TryGetValue(Name(hive, keyPath, valueName), out var changed) ? changed : _real.Read(hive, keyPath, valueName);
        }
    }

    public string? FindTopmostMissingKey(RegistryHive hive, string keyPath) => _real.FindTopmostMissingKey(hive, keyPath);

    public void Write(RegistryHive hive, string keyPath, string valueName, RegistryValueType type, object value)
    {
        lock (_changed)
        {
            _changed[Name(hive, keyPath, valueName)] = new RegistryReadResult(true, true, type, value);
        }
    }

    public void DeleteValue(RegistryHive hive, string keyPath, string valueName)
    {
        lock (_changed)
        {
            _changed[Name(hive, keyPath, valueName)] = new RegistryReadResult(true, false, null, null);
        }
    }

    public void DeleteEmptyKeys(RegistryHive hive, string keyPath, string topmost)
    {
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string keyPath) => _real.GetSubKeyNames(hive, keyPath);

    private static string Name(RegistryHive hive, string keyPath, string valueName) => $"{hive}\\{keyPath}\\{valueName}";
}

/// <summary>Power, boot and task settings that are only remembered.</summary>
internal sealed class FilmActions : ISystemActionRunner
{
    private readonly Dictionary<string, string?> _values = new(StringComparer.OrdinalIgnoreCase);

    public Task<SystemActionState> ReadAsync(SystemAction action, CancellationToken cancellationToken = default)
        => Task.FromResult(new SystemActionState(true, _values.TryGetValue(action.BackupKey, out var value) ? value : action.WindowsDefault));

    public Task<string?> ApplyAsync(SystemAction action, CancellationToken cancellationToken = default)
    {
        _values[action.BackupKey] = action.Value.Length == 0 ? null : action.DcValue is null ? action.Value : $"{action.Value}/{action.DcValue}";
        return Task.FromResult<string?>(null);
    }

    public Task<string?> RestoreAsync(SystemAction action, string? previous, CancellationToken cancellationToken = default)
    {
        _values[action.BackupKey] = previous;
        return Task.FromResult<string?>(null);
    }
}

internal sealed class FilmDrivers : IDriverInventory
{
    public Task<IReadOnlyList<DriverInfo>> GetDriversAsync(CancellationToken cancellationToken = default)
    {
        DriverInfo One(string name, string kind, string maker, string version, int daysOld, string file)
            => new(name, kind, maker, maker, version, Film.Now.AddDays(-daysOld), file, true, @"PCI\VEN_1022&DEV_1480&SUBSYS_88081043", @"PCI\VEN_1022&DEV_1480\3&11583659");

        IReadOnlyList<DriverInfo> drivers =
        [
            One("NVIDIA GeForce RTX 4070", "Display", "NVIDIA", "32.0.15.9144", 14, "oem12.inf"),
            One("NVIDIA High Definition Audio", "Media", "NVIDIA", "1.4.5.3", 120, "oem14.inf"),
            One("Realtek USB Audio", "Media", "Realtek", "6.4.0.2424", 310, "oem21.inf"),
            One("Intel(R) Ethernet Controller I225-V", "Net", "Intel", "2.1.5.7", 420, "oem9.inf"),
            One("Intel(R) Wi-Fi 6 AX200 160MHz", "Net", "Intel", "23.110.0.5", 200, "oem11.inf"),
            One("AMD PSP 11.0 Device", "SecurityDevices", "Advanced Micro Devices", "5.39.0.0", 260, "oem4.inf"),
            One("AMD GPIO Controller", "System", "Advanced Micro Devices", "2.2.0.136", 480, "oem5.inf"),
            One("AMD SMBus", "System", "Advanced Micro Devices", "5.12.0.44", 700, "oem6.inf"),
            One("Logitech G Pro X Superlight", "Mouse", "Logitech", "2026.3.1.0", 90, "oem31.inf"),
            One("ASUS Aura LED Controller", "HIDClass", "ASUSTeK", "1.0.7.2", 1100, "oem27.inf"),
            One("Samsung NVMe Controller", "SCSIAdapter", "Samsung", "3.3.0.2003", 900, "oem8.inf"),
            .. new[] { "ACPI Processor", "High precision event timer", "Microsoft Basic Display Driver", "USB Root Hub (USB 3.0)", "Generic PnP Monitor", "HID Keyboard Device", "Volume Manager", "Trusted Platform Module 2.0" }
                .Select(n => new DriverInfo(n, "System", "Microsoft", "Microsoft", "10.0.26100.1", Film.Now.AddDays(-7000), "machine.inf", true, null, null)),
        ];
        return Task.FromResult(drivers);
    }

    public Task<IReadOnlyList<ProblemDevice>> GetProblemDevicesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ProblemDevice>>([new ProblemDevice("SM Bus Controller", "Unknown", @"PCI\VEN_1022&DEV_790B\3", @"PCI\VEN_1022&DEV_790B", 28)]);
}

internal sealed class FilmRecycleBin : IRecycleBin
{
    private bool _empty;

    public (long Bytes, long Items)? Query() => _empty ? (0, 0) : (1_932_735_283, 214);

    public OperationResult Empty()
    {
        _empty = true;
        return OperationResult.Success("The Recycle Bin is empty.");
    }

    public OperationResult MoveToRecycleBin(string path) => OperationResult.Success($"{Path.GetFileName(path)} is in the Recycle Bin.");
}

internal sealed class FilmStartup : IStartupManager
{
    private readonly List<StartupItem> _items =
    [
        One("Discord", "Discord Inc.", @"C:\Users\Alex\AppData\Local\Discord\Update.exe"),
        One("Epic Games Launcher", "Epic Games, Inc.", @"C:\Program Files (x86)\Epic Games\Launcher\EpicGamesLauncher.exe"),
        One("Logitech G HUB", "Logitech", @"C:\Program Files\LGHUB\lghub.exe", StartupLocation.MachineRun),
        One("Microsoft OneDrive", "Microsoft Corporation", @"C:\Program Files\Microsoft OneDrive\OneDrive.exe"),
        One("Realtek HD Audio", "Realtek Semiconductor", @"C:\Windows\System32\RtkAudUService64.exe", StartupLocation.MachineRun),
        One("Steam", "Valve Corporation", @"C:\Program Files (x86)\Steam\steam.exe"),
        One("Windows Security", "Microsoft Corporation", @"C:\Windows\System32\SecurityHealthSystray.exe", StartupLocation.MachineRun),
        One("Spotify", "Spotify AB", @"C:\Users\Alex\AppData\Roaming\Spotify\Spotify.exe", on: false),
    ];

    public IReadOnlyList<StartupItem> List() => [.. _items];

    public OperationResult SetEnabled(StartupItem item, bool enabled)
    {
        var at = _items.FindIndex(i => i.Name == item.Name);
        _items[at] = _items[at] with { IsEnabled = enabled };
        return OperationResult.Success(enabled ? $"{item.Name} starts with Windows again." : $"{item.Name} no longer starts with Windows.");
    }

    private static StartupItem One(string name, string publisher, string path, StartupLocation location = StartupLocation.UserRun, bool on = true)
        => new(name, $"\"{path}\"", location, on, path, publisher);
}

internal sealed class FilmWinGet : IWinGetClient
{
    private readonly List<WinGetPackage> _installed =
    [
        One("7-Zip 25.01 (x64)", "7zip.7zip", "25.01", "26.06"),
        One("Discord", "Discord.Discord", "1.0.9212"),
        One("Epic Games Launcher", "EpicGames.EpicGamesLauncher", "1.3.149.0"),
        One("GIMP 3.0.4", "GIMP.GIMP.3", "3.0.4"),
        One("Google Chrome", "Google.Chrome", "145.0.7632.110"),
        One("HWiNFO 64", "REALiX.HWiNFO", "8.30", "8.36"),
        One("Logitech G HUB", "Logitech.GHUB", "2026.9.8812"),
        One("MSI Afterburner", "Guru3D.Afterburner", "4.6.6"),
        One("Notepad++", "Notepad++.Notepad++", "8.8.5"),
        One("OBS Studio", "OBSProject.OBSStudio", "32.0.2", "32.1.0"),
        One("Python 3.13", "Python.Python.3.13", "3.13.9"),
        One("Steam", "Valve.Steam", "2.10.91.91"),
        One("Visual Studio Code", "Microsoft.VisualStudioCode", "1.112.0"),
        One("VLC media player", "VideoLAN.VLC", "3.0.21", "3.0.23"),
    ];

    public Task<string?> GetVersionAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("v1.29.380");

    public async Task<IReadOnlyList<WinGetPackage>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Film.Time(TimeSpan.FromSeconds(0.6)), cancellationToken);
        return _installed.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public Task<IReadOnlyList<WinGetPackage>> ListInstalledAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<WinGetPackage>>([.. _installed]);

    public Task<IReadOnlyList<WinGetPackage>> ListUpgradesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<WinGetPackage>>(_installed.Where(p => p.HasUpdate).ToList());

    public Task<bool?> IsInstalledAsync(string packageId, CancellationToken cancellationToken = default) => Task.FromResult<bool?>(_installed.Any(p => p.Id == packageId));

    public async Task<WinGetCommandResult> RunOperationAsync(SoftwareOperationKind kind, WinGetPackage package, IProgress<string>? progress, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Film.Time(TimeSpan.FromSeconds(1.5)), cancellationToken);
        _installed.RemoveAll(p => p.Id == package.Id);
        if (kind != SoftwareOperationKind.Uninstall)
        {
            _installed.Add(package with { Version = package.AvailableVersion ?? package.Version, AvailableVersion = null });
        }

        return new WinGetCommandResult(0, string.Empty);
    }

    private static WinGetPackage One(string name, string id, string version, string? newer = null) => new(name, id, version, newer, "winget");
}

internal sealed class FilmWindowsUpdate : IWindowsUpdateClient
{
    public Task<WindowsUpdateScan> SearchAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new WindowsUpdateScan([new WindowsUpdateItem("2026-12 Cumulative Update for Windows 11 (KB5072033)", WindowsUpdateKind.Software, "Important", 812L << 20, ["5072033"], ["Security Updates"], true, false)], Film.Now));

    public Task<IReadOnlyList<UpdateHistoryEntry>> GetHistoryAsync(int maxCount, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<UpdateHistoryEntry>>([new UpdateHistoryEntry(Film.Now.AddDays(-28), "2026-11 Cumulative Update for Windows 11", UpdateHistoryResult.Succeeded, false)]);

    public bool IsRestartPending() => false;
}

internal sealed class FilmRestorePoints : IRestorePointService
{
    private readonly List<RestorePoint> _points = [new(41, "avgstef: before the Gaming level", Film.Now.AddDays(-2))];

    public Task<RestorePointStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(new RestorePointStatus(true, "System Restore is on.", [.. _points]));

    public Task<OperationResult> CreateAsync(string description, CancellationToken cancellationToken = default)
    {
        _points.Insert(0, new RestorePoint(42, description, Film.Now));
        return Task.FromResult(OperationResult.Success("Restore point created."));
    }
}

internal sealed class FilmStoreApps : IAppxManager
{
    private readonly List<AppxPackageInfo> _apps = new[]
    {
        "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.GetHelp", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.MicrosoftOfficeHub", "Microsoft.WindowsFeedbackHub",
        "Clipchamp.Clipchamp", "king.com.CandyCrushSaga", "Microsoft.Todos", "Microsoft.PowerAutomateDesktop", "Microsoft.YourPhone", "MSTeams", "Microsoft.OutlookForWindows",
        "Microsoft.GamingApp", "Microsoft.WindowsCamera", "Microsoft.WindowsAlarms", "Microsoft.Windows.Photos",
        "Microsoft.WindowsStore", "Microsoft.WindowsCalculator", "Microsoft.WindowsTerminal", "Microsoft.SecHealthUI", "Microsoft.DesktopAppInstaller", "Microsoft.Paint", "Microsoft.WindowsNotepad",
    }.Select(n => new AppxPackageInfo(n, n + "_2026.1.0.0_x64__8wekyb3d8bbwe", "Microsoft", "2026.1.0.0", null, false, false, "Store", [])).ToList();

    public Task<IReadOnlyList<AppxPackageInfo>> GetInstalledAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AppxPackageInfo>>([.. _apps]);

    public async Task<ProcessResult> RemoveAsync(string packageFullName, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Film.Time(TimeSpan.FromSeconds(0.35)), cancellationToken);
        _apps.RemoveAll(a => a.FullName == packageFullName);
        return new ProcessResult(0, string.Empty, string.Empty);
    }

    public Task<ProcessResult> RegisterAsync(string manifestPath, CancellationToken cancellationToken = default) => Task.FromResult(new ProcessResult(0, string.Empty, string.Empty));
}

/// <summary>The answers of servers as seen from a home in central Europe.</summary>
internal sealed class FilmProbe : INetworkProbe
{
    private static readonly Dictionary<string, double> Delays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eu-central"] = 14, ["eu-west"] = 38, ["eu-north"] = 33, ["eu-south"] = 17, ["us-east"] = 101, ["us-west"] = 158, ["sa-east"] = 212,
        ["me-south"] = 96, ["ap-northeast"] = 238, ["ap-southeast"] = 171, ["ap-south"] = 129, ["au"] = 262,
        ["1.1.1.1"] = 8, ["8.8.8.8"] = 13, ["9.9.9.9"] = 11, ["208.67.222.222"] = 19, ["94.140.14.14"] = 27, ["192.168.1.1"] = 23,
    };

    public Task<LatencyResult> PingAsync(string name, string host, int count, CancellationToken cancellationToken = default)
        => AnswerAsync(name, host == "192.168.1.1" ? 0.9 : 8, count, 0.35, cancellationToken);

    public Task<LatencyResult> ConnectAsync(LatencyTarget target, int count, CancellationToken cancellationToken = default)
        => AnswerAsync(target.Name, Delays.GetValueOrDefault(target.Id, 60), count, 0.22, cancellationToken);

    public Task<LatencyResult> DnsAsync(string name, string serverAddress, IReadOnlyList<string> names, CancellationToken cancellationToken = default)
        => AnswerAsync(name, Delays.GetValueOrDefault(serverAddress, 22), names.Count, 0.3, cancellationToken);

    public string? FindGateway() => "192.168.1.1";

    private static async Task<LatencyResult> AnswerAsync(string name, double delay, int count, double seconds, CancellationToken cancellationToken)
    {
        await Task.Delay(Film.Time(TimeSpan.FromSeconds(seconds)), cancellationToken);
        return new LatencyResult(name, Enumerable.Range(0, Math.Max(2, count)).Select(i => (double?)Math.Round(delay * (1 + (0.05 * Math.Sin(i * 1.9))), 1)).ToList());
    }
}

/// <summary>One controller whose left stick does not come back to the middle.</summary>
internal sealed class FilmGamepad : IGamepadReader
{
    private uint _packet;

    public GamepadState? Read(int index)
    {
        if (index != 0)
        {
            return null;
        }

        var t = Film.Now.TimeOfDay.TotalSeconds % 6;
        var isUsed = t > 3.6;
        var button = !isUsed ? 0 : ((int)(t * 2.5) % 4) switch { 0 => GamepadButton.A, 1 => GamepadButton.B, 2 => GamepadButton.X, _ => GamepadButton.Y };
        return new GamepadState(0, (ushort)button, isUsed ? 0.8 * Math.Cos(t * 4) : 0.13, isUsed ? 0.8 * Math.Sin(t * 4) : 0.05, 0.01, 0, 0, isUsed ? 0.5 + (0.5 * Math.Sin(t * 3)) : 0, ++_packet);
    }

    public bool Vibrate(int index, double left, double right) => true;
}

internal sealed class FilmFiles : IFileDialogService
{
    public string? PickFile(string title, string filter) => null;

    public string? PickSaveFile(string title, string filter, string defaultName) => null;

    public string? PickFolder(string title) => Environment.GetEnvironmentVariable("AVGSTEF_FILM_FOLDER");
}

internal sealed class FilmBroadcaster : ISettingsBroadcaster
{
    public void NotifySettingsChanged()
    {
    }
}

internal sealed class FilmWallpaper : IWallpaperService
{
    private string? _path = Path.Combine(Environment.GetEnvironmentVariable("AVGSTEF_FILM_ART") ?? string.Empty, "supertuxkart-hero.jpg");

    public string? GetCurrent() => _path;

    public OperationResult Set(string path)
    {
        _path = path;
        return OperationResult.Success("Wallpaper changed.");
    }
}
