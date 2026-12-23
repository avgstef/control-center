using System.ComponentModel;
using System.Diagnostics;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Shell;

/// <summary>Opens built-in Windows tools through the shell, exactly as if the user had started them.</summary>
public sealed class WindowsShellLauncher : IShellLauncher
{
    private const int ErrorCancelled = 1223;

    private readonly ILogger<WindowsShellLauncher> _logger;

    public WindowsShellLauncher(ILogger<WindowsShellLauncher> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public static (string Target, string DisplayName) Describe(SystemTool tool) => tool switch
    {
        SystemTool.WindowsSettings => ("ms-settings:", "Windows Settings"),
        SystemTool.WindowsUpdateSettings => ("ms-settings:windowsupdate", "Windows Update"),
        SystemTool.InstalledApps => ("ms-settings:appsfeatures", "Installed apps"),
        SystemTool.TaskManager => ("taskmgr.exe", "Task Manager"),
        SystemTool.DeviceManager => ("devmgmt.msc", "Device Manager"),
        SystemTool.DiskCleanup => ("cleanmgr.exe", "Disk Cleanup"),
        SystemTool.SystemRestore => ("rstrui.exe", "System Restore"),
        SystemTool.SystemProtection => ("SystemPropertiesProtection.exe", "System Protection settings"),
        SystemTool.PersonalizationSettings => ("ms-settings:personalization", "Personalization settings"),
        SystemTool.WindowsUpdateHistory => ("ms-settings:windowsupdate-history", "Update history"),
        SystemTool.OptionalUpdates => ("ms-settings:windowsupdate-optionalupdates", "Optional updates"),
        SystemTool.StartupAppsSettings => ("ms-settings:startupapps", "Startup apps settings"),
        SystemTool.StorageSettings => ("ms-settings:storagesense", "Storage settings"),
        SystemTool.RecycleBin => ("shell:RecycleBinFolder", "Recycle Bin"),
        _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, "Unknown system tool."),
    };

    public OperationResult Launch(SystemTool tool)
    {
        var (target, name) = Describe(tool);

        // Windows' own programs start from their own folder; a bare name could be answered by another program.
        return target.Contains(':', StringComparison.Ordinal)
            ? Start(target, name)
            : Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), target), name, keepRights: true);
    }

    public OperationResult OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return OperationResult.Failure($"The folder does not exist: {path}");
        }

        return Start(path, "the folder");
    }

    public OperationResult OpenUri(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
            || parsed.Scheme is not ("https" or "ms-windows-store"))
        {
            return OperationResult.Failure($"Refused to open an unsupported link: {uri}");
        }

        return Start(parsed.OriginalString, parsed.Scheme == "https" ? "the web page" : "the Microsoft Store");
    }

    /// <summary>Only the start links of the game launchers avgstef reads, so a crafted entry cannot open anything else.</summary>
    public static readonly string[] GameLinkSchemes = ["steam", "com.epicgames.launcher", "uplay", "msxbox", "goggalaxy"];

    public OperationResult OpenGameLink(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !GameLinkSchemes.Contains(parsed.Scheme, StringComparer.OrdinalIgnoreCase))
        {
            return OperationResult.Failure($"Refused to open an unsupported link: {uri}");
        }

        return Start(parsed.OriginalString, "the game");
    }

    public OperationResult StartProgram(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(executablePath))
        {
            return OperationResult.Failure($"The program does not exist: {executablePath}");
        }

        var folder = Path.GetDirectoryName(executablePath) ?? string.Empty;
        try
        {
            if (Environment.IsPrivilegedProcess)
            {
                NormalRights.Open(executablePath, folder);
            }
            else
            {
                using var process = Process.Start(new ProcessStartInfo(executablePath) { UseShellExecute = true, WorkingDirectory = folder });
            }

            _logger.LogInformation("Started {Program}", executablePath);
            return OperationResult.Success($"Started {Path.GetFileNameWithoutExtension(executablePath)}.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return OperationResult.Failure("The program was not started because the permission prompt was cancelled.", ex);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _logger.LogError(ex, "Failed to start {Program}", executablePath);
            return OperationResult.Failure($"Could not start the program: {ex.Message}", ex);
        }
    }

    public OperationResult RestartExplorer()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            var session = current.SessionId;
            foreach (var process in Process.GetProcessesByName("explorer"))
            {
                using (process)
                {
                    // Only this user's own session; other signed-in users are never affected.
                    if (process.SessionId == session)
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                }
            }

            // Windows usually restarts Explorer by itself; start it if it did not.
            Thread.Sleep(1500);
            if (Process.GetProcessesByName("explorer").Length == 0)
            {
                using var started = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = true });
            }

            _logger.LogInformation("Restarted Explorer");
            return OperationResult.Success("Explorer restarted.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            _logger.LogError(ex, "Restarting Explorer failed");
            return OperationResult.Failure($"Explorer could not be restarted: {ex.Message}. Signing out and back in has the same effect.", ex);
        }
    }

    private OperationResult Start(string target, string displayName, bool keepRights = false)
    {
        try
        {
            if (Environment.IsPrivilegedProcess && !keepRights)
            {
                NormalRights.Open(target);
            }
            else
            {
                using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }

            _logger.LogInformation("Opened {ShellTarget}", target);
            return OperationResult.Success($"Opened {displayName}.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            _logger.LogInformation("User cancelled the elevation prompt for {ShellTarget}", target);
            return OperationResult.Failure($"{displayName} was not opened because the permission prompt was cancelled.", ex);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _logger.LogError(ex, "Failed to open {ShellTarget}", target);
            return OperationResult.Failure($"Could not open {displayName}: {ex.Message}", ex);
        }
    }
}
