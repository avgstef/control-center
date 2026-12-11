using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace avgstef.App.Services;

/// <summary>Optional Windows 11 window refinements. Older systems simply ignore them.</summary>
internal static class WindowEffects
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    public static void Apply(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        TrySetAttribute(handle, DwmwaUseImmersiveDarkMode, 1);
        TrySetAttribute(handle, DwmwaWindowCornerPreference, DwmwcpRound);
    }

    private static void TrySetAttribute(IntPtr handle, int attribute, int value)
    {
        try
        {
            _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
