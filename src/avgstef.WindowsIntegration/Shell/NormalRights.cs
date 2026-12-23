using System.Runtime.InteropServices;

namespace avgstef.WindowsIntegration.Shell;

/// <summary>
/// Opens something with the user's normal rights although avgstef runs as administrator, by asking the desktop to do it.
/// Games, launchers and browsers must not get administrator rights only because avgstef has them.
/// </summary>
internal static class NormalRights
{
    private const int DesktopWindow = 8;
    private const int NeedDispatch = 1;
    private const int ShowNormally = 1;
    private const uint Background = 0;

    /// <exception cref="InvalidOperationException">The desktop does not answer.</exception>
    public static void Open(string target, string folder = "")
    {
        object? windows = null;
        try
        {
            windows = new ShellWindows();
            object desktop = 0;
            object nothing = new();
            var provider = (IServiceProvider)((IShellWindows)windows).FindWindowSW(ref desktop, ref nothing, DesktopWindow, out _, NeedDispatch);
            var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            var browserId = typeof(IShellBrowser).GUID;
            var browser = (IShellBrowser)provider.QueryService(ref service, ref browserId);
            var dispatchId = new Guid("00020400-0000-0000-C000-000000000046");
            dynamic view = browser.QueryActiveShellView().GetItemObject(Background, ref dispatchId);
            view.Application.ShellExecute(target, string.Empty, folder, string.Empty, ShowNormally);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or NullReferenceException or FileNotFoundException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            throw new InvalidOperationException("the Windows desktop did not answer", ex);
        }
        finally
        {
            if (windows is not null)
            {
                Marshal.FinalReleaseComObject(windows);
            }
        }
    }

    [ComImport]
    [Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class ShellWindows;

    [ComImport]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellWindows
    {
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object location, [MarshalAs(UnmanagedType.Struct)] ref object root, int kind, out int window, int options);
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        object QueryService(ref Guid service, ref Guid id);
    }

    [ComImport]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void _VtblGap1_12();

        IShellView QueryActiveShellView();
    }

    [ComImport]
    [Guid("000214E3-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void _VtblGap1_12();

        [return: MarshalAs(UnmanagedType.IDispatch)]
        object GetItemObject(uint item, ref Guid id);
    }
}
