using System.ComponentModel;
using System.Text;
using avgstef.Core.Personalization;
using avgstef.Core.Results;
using avgstef.WindowsIntegration.Native;

namespace avgstef.WindowsIntegration.Personalization;

/// <summary>Reads and sets the desktop wallpaper through SystemParametersInfo, the same call Windows Settings uses.</summary>
public sealed class WindowsWallpaperService : IWallpaperService
{
    public string? GetCurrent()
    {
        var buffer = new StringBuilder(1024);
        if (!NativeMethods.SystemParametersInfo(NativeMethods.SPI_GETDESKWALLPAPER, (uint)buffer.Capacity, buffer, 0))
        {
            return null;
        }

        var path = buffer.ToString();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    public OperationResult Set(string path)
    {
        if (!WallpaperFiles.IsAcceptable(path))
        {
            return OperationResult.Failure("The wallpaper must be an existing local JPG, PNG or BMP image.");
        }

        if (!NativeMethods.SystemParametersInfoSet(NativeMethods.SPI_SETDESKWALLPAPER, 0, path, NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE))
        {
            var error = new Win32Exception();
            return OperationResult.Failure("Windows refused the wallpaper: " + error.Message, error);
        }

        return OperationResult.Success("Wallpaper changed.");
    }
}

/// <summary>Broadcasts WM_SETTINGCHANGE so the taskbar, Start and apps pick up theme changes, and refreshes desktop icons.</summary>
public sealed class WindowsSettingsBroadcaster : ISettingsBroadcaster
{
    private static readonly string[] Areas = ["ImmersiveColorSet", "TraySettings", "WindowsThemeElement"];

    public void NotifySettingsChanged()
    {
        foreach (var area in Areas)
        {
            NativeMethods.SendMessageTimeout(NativeMethods.HWND_BROADCAST, NativeMethods.WM_SETTINGCHANGE, IntPtr.Zero, area,
                NativeMethods.SMTO_ABORTIFHUNG, 500, out _);
        }

        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }
}
