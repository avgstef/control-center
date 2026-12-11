using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using avgstef.App.Services;
using avgstef.App.ViewModels;

namespace avgstef.App;

/// <summary>
/// The custom application shell window. Code-behind is limited to window chrome behaviour
/// (caption buttons, maximize padding, keyboard shortcut focus); all state lives in <see cref="ShellViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{

    private readonly LiveMonitorService _monitor;

    public MainWindow(ShellViewModel viewModel, LiveMonitorService monitor)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        InitializeComponent();
        DataContext = viewModel;
        FitToWorkArea();

        SourceInitialized += (_, _) =>
        {
            WindowEffects.Apply(this);
            (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(WindowProc);
        };
        StateChanged += (_, _) => UpdateForWindowState();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>Starts at 1366 × 768 but never larger than the screen's usable area (e.g. on 1366 × 768 laptops).</summary>
    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
    }

    private void UpdateForWindowState()
    {
        // Live sampling stops while minimized, so avgstef uses no CPU when you are not looking at it.
        if (WindowState == WindowState.Minimized)
        {
            _monitor.Pause();
            return;
        }

        _monitor.Resume();
        var maximized = WindowState == WindowState.Maximized;

        // WM_GETMINMAXINFO below makes a maximized window exactly fill the screen's usable area (taskbar excluded),
        // so no padding guesswork is needed at any display scaling.
        RootBorder.Margin = new Thickness(0);
        RootBorder.BorderThickness = maximized ? new Thickness(0) : new Thickness(1);
        MaximizeIcon.IconKey = maximized ? "Icon.RestoreWindow" : "Icon.Maximize";
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
    }

    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x2;
    private const uint AbmGetState = 0x4;
    private const int AbsAutoHide = 0x1;

    /// <summary>
    /// A borderless (WindowChrome) window is maximized to the full monitor plus its resize frame, so it covers the
    /// taskbar and its top and bottom edges are cut off. Answering WM_GETMINMAXINFO with the monitor's work area
    /// (in device pixels, so every DPI and multi-monitor layout is right) keeps the top bar and dock fully visible.
    /// </summary>
    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmGetMinMaxInfo)
        {
            return IntPtr.Zero;
        }

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return IntPtr.Zero;
        }

        var minMax = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var work = info.Work;
        var full = info.Monitor;
        minMax.MaxPosition = new NativePoint { X = work.Left - full.Left, Y = work.Top - full.Top };
        minMax.MaxSize = new NativePoint { X = work.Right - work.Left, Y = work.Bottom - work.Top };

        // An auto-hidden taskbar only reappears if one pixel of the screen edge stays free.
        if (work.Bottom == full.Bottom && work.Top == full.Top && IsTaskbarAutoHide())
        {
            minMax.MaxSize = new NativePoint { X = minMax.MaxSize.X, Y = minMax.MaxSize.Y - 1 };
        }

        Marshal.StructureToPtr(minMax, lParam, true);
        handled = true;
        return IntPtr.Zero;
    }

    private static bool IsTaskbarAutoHide()
    {
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        return (SHAppBarMessage(AbmGetState, ref data).ToInt64() & AbsAutoHide) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public uint CallbackMessage;
        public uint Edge;
        public NativeRect Rect;
        public IntPtr Param;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(uint message, ref AppBarData data);

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
}
