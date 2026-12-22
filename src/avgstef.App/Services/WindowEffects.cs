using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace avgstef.App.Services;

/// <summary>Optional Windows 11 window refinements. Older systems simply ignore them.</summary>
internal static class WindowEffects
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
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

    /// <summary>Colours the thin edge Windows 11 draws around the window: the accent while it is in use.</summary>
    public static void SetEdge(Window window, bool active)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != IntPtr.Zero && Application.Current?.TryFindResource("Color.Accent") is System.Windows.Media.Color accent)
        {
            var share = active ? 0.55 : 0.18;
            int Part(byte value) => (int)(value * share) + 14;
            TrySetAttribute(handle, DwmwaBorderColor, Part(accent.R) | (Part(accent.G) << 8) | (Part(accent.B) << 16));
        }
    }

    /// <summary>Gives avgstef its own taskbar identity, so Windows shows the window's icon and not an old remembered one.</summary>
    public static void SetIdentity(string id)
    {
        try
        {
            _ = SetCurrentProcessExplicitAppUserModelID(id);
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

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
