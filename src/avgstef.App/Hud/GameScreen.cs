using System.Diagnostics;
using System.Runtime.InteropServices;
using avgstef.App.Services;

namespace avgstef.App.Hud;

/// <summary>A place in real pixels, which mean the same on every monitor.</summary>
internal readonly record struct PixelArea(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;

    public int Bottom => Top + Height;

    /// <summary>True when a window fills a monitor, as a borderless or full screen game does.</summary>
    public bool Covers(PixelArea monitor)
        => Left <= monitor.Left && Top <= monitor.Top && Right >= monitor.Right && Bottom >= monitor.Bottom;

    /// <summary>The top left corner of something in one of the four corners, a little away from the edge.</summary>
    public (int X, int Y) Corner(bool left, bool top, int width, int height, int edge)
        => (left ? Left + edge : Right - width - edge, top ? Top + edge : Bottom - height - edge);

    /// <summary>The top left corner of a square exactly in the middle. An even side keeps the middle between two pixels.</summary>
    public (int X, int Y) Middle(int side) => (Left + ((Width - side) / 2), Top + ((Height - side) / 2));
}

internal sealed record GameMonitor(IntPtr Handle, PixelArea Area);

/// <summary>Finds the monitor a game runs on, so the overlay and the crosshair appear there and not only on the main screen.</summary>
internal static class GameScreen
{
    private const uint Nearest = 2;
    private const int MainScreen = 1;

    /// <summary>These can fill a screen but are never the game.</summary>
    private static readonly HashSet<string> NotGames = new(["explorer", "avgstef", "dwm", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "lockapp"], StringComparer.OrdinalIgnoreCase);

    private static IntPtr _last;

    /// <summary>
    /// The monitor of the running game when it is not the main one; otherwise null. While another window is in front, the
    /// last answer stays.
    /// </summary>
    public static GameMonitor? Find(GameBoostService boost)
    {
        if (!boost.IsGameRunning)
        {
            _last = IntPtr.Zero;
            return null;
        }

        var window = GetForegroundWindow();
        if (window != IntPtr.Zero && GetWindowRect(window, out var place)
            && Read(MonitorFromWindow(window, Nearest)) is { } under
            && IsGame(window, place.ToArea(), under.Area, boost.ActiveGame?.ProcessName))
        {
            _last = under.Handle;
        }

        return _last != IntPtr.Zero && Read(_last) is { } monitor && !IsMain(_last) ? monitor : null;
    }

    /// <summary>The monitor a window of avgstef is on now.</summary>
    public static IntPtr Under(IntPtr window) => MonitorFromWindow(window, Nearest);

    private static bool IsGame(IntPtr window, PixelArea place, PixelArea monitor, string? game)
    {
        if (GetWindowThreadProcessId(window, out var id) == 0)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById((int)id);
            var name = process.ProcessName;
            return string.Equals(name, game, StringComparison.OrdinalIgnoreCase) || (!NotGames.Contains(name) && place.Covers(monitor));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static GameMonitor? Read(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) ? new GameMonitor(monitor, info.Monitor.ToArea()) : null;
    }

    private static bool IsMain(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(monitor, ref info) && (info.Flags & MainScreen) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly PixelArea ToArea() => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(IntPtr window, out NativeRect place);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
