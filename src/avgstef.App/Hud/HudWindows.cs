using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace avgstef.App.Hud;

/// <summary>Window tricks shared by the overlay, the widgets and the blind test. All of them are ordinary windows: nothing is loaded into a game.</summary>
internal static class HudWindows
{
    private const int ExStyle = -20;
    private const long Transparent = 0x20;
    private const long ToolWindow = 0x80;
    private const long NoActivate = 0x08000000;
    private const uint NoSize = 0x1, NoMove = 0x2, NoActivatePosition = 0x10;
    private const int PositionChanging = 0x46;
    private const uint NoZOrder = 0x4;
    private static readonly IntPtr Topmost = new(-1);
    private static readonly IntPtr Bottom = new(1);

    /// <summary>A see-through window without a taskbar button that never takes the focus away from the game.</summary>
    public static Window Create(object content, bool topmost) => new()
    {
        Title = "avgstef",
        WindowStyle = WindowStyle.None,
        AllowsTransparency = true,
        Background = Brushes.Transparent,
        ResizeMode = ResizeMode.NoResize,
        ShowInTaskbar = false,
        ShowActivated = false,
        Topmost = topmost,
        SizeToContent = SizeToContent.WidthAndHeight,
        UseLayoutRounding = true,
        Content = content,
    };

    /// <summary>Clicks go through to whatever is underneath.</summary>
    public static void MakeClickThrough(Window window) => AddStyles(window, Transparent | ToolWindow | NoActivate);

    public static void MakeToolWindow(Window window) => AddStyles(window, ToolWindow | NoActivate);

    public static void BringToTop(Window window)
        => SetWindowPos(new WindowInteropHelper(window).Handle, Topmost, 0, 0, 0, 0, NoSize | NoMove | NoActivatePosition);

    /// <summary>
    /// Brings a window to another monitor first, because its size there depends on that monitor's scale. Returns its place
    /// and size in real pixels.
    /// </summary>
    public static PixelArea BringTo(Window window, GameMonitor monitor)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (GameScreen.Under(handle) != monitor.Handle)
        {
            MoveTo(window, monitor.Area.Left + (monitor.Area.Width / 4), monitor.Area.Top + (monitor.Area.Height / 4));
            window.UpdateLayout();
        }

        return GameScreen.GetWindowRect(handle, out var place) ? place.ToArea() : default;
    }

    /// <summary>Moves a window to real pixels, which mean the same on every monitor.</summary>
    public static void MoveTo(Window window, int x, int y)
    {
        // An animation would hold the window at its old place.
        window.BeginAnimation(Window.LeftProperty, null);
        window.BeginAnimation(Window.TopProperty, null);
        SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, x, y, 0, 0, NoSize | NoZOrder | NoActivatePosition);
    }

    /// <summary>Keeps a widget on the desktop, below every normal window.</summary>
    public static void KeepAtBottom(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        SetWindowPos(handle, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivatePosition);
        HwndSource.FromHwnd(handle)?.AddHook(StayBelow);
    }

    private static IntPtr StayBelow(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == PositionChanging)
        {
            var position = Marshal.PtrToStructure<WindowPosition>(lParam);
            position.InsertAfter = Bottom;
            position.Flags &= ~NoZOrder;
            Marshal.StructureToPtr(position, lParam, false);
        }

        return IntPtr.Zero;
    }

    private static void AddStyles(Window window, long styles)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowLongPtr(handle, ExStyle, new IntPtr(GetWindowLongPtr(handle, ExStyle).ToInt64() | styles));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public IntPtr Window;
        public IntPtr InsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
