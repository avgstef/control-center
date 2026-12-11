using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace avgstef.WindowsIntegration.SystemInfo;

/// <summary>Reads system information from the registry and .NET runtime APIs. Never writes anything.</summary>
public sealed class WindowsSystemInfoProvider : ISystemInfoProvider
{
    private const string CurrentVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string ProcessorKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";

    private readonly ILogger<WindowsSystemInfoProvider> _logger;

    public WindowsSystemInfoProvider(ILogger<WindowsSystemInfoProvider> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public string MachineName => Environment.MachineName;

    public OperatingSystemInfo GetOperatingSystem()
    {
        var productName = string.Empty;
        var edition = string.Empty;
        var displayVersion = string.Empty;
        var build = Environment.OSVersion.Version.Build;
        var revision = 0;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(CurrentVersionKey);
            if (key is not null)
            {
                productName = key.GetValue("ProductName") as string ?? string.Empty;
                edition = key.GetValue("EditionID") as string ?? string.Empty;
                displayVersion = key.GetValue("DisplayVersion") as string
                    ?? key.GetValue("ReleaseId") as string
                    ?? string.Empty;

                if (int.TryParse(key.GetValue("CurrentBuildNumber") as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var registryBuild))
                {
                    build = registryBuild;
                }

                if (key.GetValue("UBR") is int ubr)
                {
                    revision = ubr;
                }
            }
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read Windows version details from the registry");
        }

        return new OperatingSystemInfo(
            WindowsProductNameNormalizer.Normalize(productName, build),
            string.IsNullOrWhiteSpace(edition) ? "Unknown edition" : edition,
            displayVersion,
            build,
            revision,
            RuntimeInformation.OSArchitecture.ToString());
    }

    public ProcessorInfo GetProcessor()
    {
        var name = string.Empty;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ProcessorKey);
            name = (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? string.Empty;
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read the processor name from the registry");
        }

        return new ProcessorInfo(
            string.IsNullOrWhiteSpace(name) ? "Processor name not reported" : name,
            Environment.ProcessorCount);
    }

    public IReadOnlyList<DriveSnapshot> GetFixedDrives()
    {
        var result = new List<DriveSnapshot>();
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not enumerate drives");
            return result;
        }

        foreach (var drive in drives)
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                result.Add(new DriveSnapshot(
                    drive.RootDirectory.FullName,
                    drive.VolumeLabel,
                    drive.DriveFormat,
                    drive.TotalSize,
                    drive.TotalFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Skipped drive {DriveName}", drive.Name);
            }
        }

        return result;
    }

    public TimeSpan GetUptime() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    public bool IsProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
