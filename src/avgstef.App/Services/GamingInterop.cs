using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace avgstef.App.Services;

/// <summary>Program icons for games without cover art, read through the Windows shell and cached.</summary>
public static class ExecutableIcons
{
    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiLargeIcon = 0x0;

    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A frozen 32 × 32 icon, or null. Safe to call from a background thread.</summary>
    public static ImageSource? Get(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            return null;
        }

        return Cache.GetOrAdd(executablePath, Load);
    }

    private static ImageSource? Load(string path)
    {
        var info = new ShFileInfo();
        var result = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
        if (result == IntPtr.Zero || info.Icon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            DestroyIcon(info.Icon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}

/// <summary>
/// Counts raw mouse reports (WM_INPUT) while the pointer moves over avgstef, which reveals the mouse's real polling
/// rate (125, 500, 1000 Hz and up). Registered only while the input tester is open, and only for avgstef's window.
/// </summary>
public sealed class MousePollingMeter : IDisposable
{
    private const int WmInput = 0x00FF;
    private const uint RidevRemove = 0x1;

    private HwndSource? _source;
    private int _count;

    /// <summary>Raw mouse reports received since the last call; resets the counter.</summary>
    public int TakeCount() => Interlocked.Exchange(ref _count, 0);

    public bool IsActive => _source is not null;

    public bool Start(Visual visual)
    {
        if (_source is not null)
        {
            return true;
        }

        if (PresentationSource.FromVisual(visual) is not HwndSource source)
        {
            return false;
        }

        var device = new RawInputDevice { UsagePage = 0x01, Usage = 0x02, Flags = 0, Target = source.Handle };
        if (!RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RawInputDevice>()))
        {
            return false;
        }

        _source = source;
        _source.AddHook(Hook);
        return true;
    }

    public void Stop()
    {
        if (_source is null)
        {
            return;
        }

        _source.RemoveHook(Hook);
        var device = new RawInputDevice { UsagePage = 0x01, Usage = 0x02, Flags = RidevRemove, Target = IntPtr.Zero };
        RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RawInputDevice>());
        _source = null;
        Interlocked.Exchange(ref _count, 0);
    }

    public void Dispose() => Stop();

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmInput)
        {
            Interlocked.Increment(ref _count);
        }

        return IntPtr.Zero; // never handled: Windows still processes the message normally
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);
}
