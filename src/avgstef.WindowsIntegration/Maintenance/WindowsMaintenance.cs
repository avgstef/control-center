using avgstef.Core.Formatting;
using System.Diagnostics;
using System.Runtime.InteropServices;
using avgstef.Core.Maintenance;
using avgstef.Core.Results;
using avgstef.WindowsIntegration.Native;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace avgstef.WindowsIntegration.Maintenance;

public sealed class WindowsRecycleBin : IRecycleBin
{
    private const int EmptyBinResult = unchecked((int)0x8000FFFF);

    public (long Bytes, long Items)? Query()
    {
        var info = new NativeMethods.SHQUERYRBINFO { cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>() };
        return NativeMethods.SHQueryRecycleBin(null, ref info) == 0 ? (info.i64Size, info.i64NumItems) : null;
    }

    public OperationResult Empty()
    {
        var result = NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null,
            NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);

        // Windows returns E_UNEXPECTED when the bin was already empty.
        if (result != 0 && result != EmptyBinResult)
        {
            return OperationResult.Failure($"Windows could not empty the Recycle Bin (0x{result:X8}).");
        }

        return Query() is { Items: > 0 } left
            ? OperationResult.Failure($"{Amount.Of(left.Items, "item")} {Amount.Is(left.Items)} still in the Recycle Bin; they may be in use.")
            : OperationResult.Success("The Recycle Bin is empty.");
    }

    public OperationResult MoveToRecycleBin(string path)
    {
        if (!File.Exists(path))
        {
            return OperationResult.Failure("The file no longer exists.");
        }

        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return OperationResult.Failure("The file could not be moved to the Recycle Bin: " + ex.Message, ex);
        }

        return File.Exists(path)
            ? OperationResult.Failure("Windows kept the file in place.")
            : OperationResult.Success("Moved to the Recycle Bin. You can restore it from there.");
    }
}

public sealed class ProcessInspector : IProcessInspector
{
    public bool IsRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }
}

/// <summary>
/// Startup apps from the Run keys and Startup folders, enabled or disabled through the StartupApproved flags that
/// Task Manager and Settings use. Entries are never deleted, so every change is reversible anywhere in Windows.
/// </summary>
public sealed class WindowsStartupManager : IStartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Key = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    private readonly TimeProvider _time;
    private readonly ILogger<WindowsStartupManager> _logger;

    public WindowsStartupManager(TimeProvider time, ILogger<WindowsStartupManager> logger)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<StartupItem> List()
    {
        var items = new List<StartupItem>();
        ReadRunKey(items, Registry.CurrentUser, RunKey, StartupLocation.UserRun);
        ReadRunKey(items, Registry.LocalMachine, RunKey, StartupLocation.MachineRun);
        ReadRunKey(items, Registry.LocalMachine, Run32Key, StartupLocation.MachineRun32);
        ReadFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupLocation.UserStartupFolder);
        ReadFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), StartupLocation.CommonStartupFolder);
        return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public OperationResult SetEnabled(StartupItem item, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(item);
        var (hive, subKey) = ApprovalKey(item.Location);
        var valueName = ApprovalValueName(item);
        try
        {
            using var key = hive.CreateSubKey(subKey, writable: true)
                            ?? throw new IOException("The StartupApproved key could not be opened.");
            key.SetValue(valueName, StartupApproval.Create(enabled, _time.GetUtcNow()), RegistryValueKind.Binary);
            var check = StartupApproval.IsEnabled(key.GetValue(valueName) as byte[]);
            if (check != enabled)
            {
                return OperationResult.Failure("Windows did not keep the change.");
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger.LogWarning(ex, "Changing startup item {Name} failed", item.Name);
            return OperationResult.Failure(item.RequiresAdministrator
                ? "This startup app is set for all users; changing it needs administrator rights."
                : "Windows refused the change: " + ex.Message, ex);
        }

        return OperationResult.Success($"{item.Name} will {(enabled ? string.Empty : "no longer ")}start with Windows.");
    }

    private void ReadRunKey(List<StartupItem> items, RegistryKey hive, string path, StartupLocation location)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            if (key is null)
            {
                return;
            }

            var (approvedHive, approvedKey) = ApprovalKey(location);
            using var approved = approvedHive.OpenSubKey(approvedKey);
            foreach (var name in key.GetValueNames().Where(n => n.Length > 0))
            {
                var command = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? string.Empty;
                var enabled = StartupApproval.IsEnabled(approved?.GetValue(name) as byte[]);
                var file = StartupCommand.ExtractPath(command);
                items.Add(new StartupItem(name, command, location, enabled, file, Publisher(file)));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger.LogDebug(ex, "Could not read {Path}", path);
        }
    }

    private void ReadFolder(List<StartupItem> items, string folder, StartupLocation location)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            var (approvedHive, approvedKey) = ApprovalKey(location);
            using var approved = approvedHive.OpenSubKey(approvedKey);
            foreach (var file in Directory.EnumerateFiles(folder).Where(f => !string.Equals(Path.GetFileName(f), "desktop.ini", StringComparison.OrdinalIgnoreCase)))
            {
                var fileName = Path.GetFileName(file);
                var enabled = StartupApproval.IsEnabled(approved?.GetValue(fileName) as byte[]);
                items.Add(new StartupItem(Path.GetFileNameWithoutExtension(file), file, location, enabled, file, null));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            _logger.LogDebug(ex, "Could not read {Folder}", folder);
        }
    }

    private static (RegistryKey Hive, string Key) ApprovalKey(StartupLocation location) => location switch
    {
        StartupLocation.UserRun => (Registry.CurrentUser, ApprovedRoot + @"\Run"),
        StartupLocation.MachineRun => (Registry.LocalMachine, ApprovedRoot + @"\Run"),
        StartupLocation.MachineRun32 => (Registry.LocalMachine, ApprovedRoot + @"\Run32"),
        StartupLocation.UserStartupFolder => (Registry.CurrentUser, ApprovedRoot + @"\StartupFolder"),
        _ => (Registry.LocalMachine, ApprovedRoot + @"\StartupFolder"),
    };

    /// <summary>Run entries are keyed by value name; Startup folder entries by file name.</summary>
    private static string ApprovalValueName(StartupItem item)
        => item.Location is StartupLocation.UserStartupFolder or StartupLocation.CommonStartupFolder ? Path.GetFileName(item.Command) : item.Name;

    private static string? Publisher(string? file)
    {
        try
        {
            return file is not null && File.Exists(file) ? FileVersionInfo.GetVersionInfo(file).CompanyName?.Trim() is { Length: > 0 } company ? company : null : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
