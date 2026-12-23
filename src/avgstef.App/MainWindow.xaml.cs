using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Configuration;
using avgstef.Modules.Gaming;
using avgstef.Resources.Controls;

namespace avgstef.App;

/// <summary>
/// The custom application shell window. Code-behind is limited to window chrome behaviour
/// (caption buttons, maximize padding, keyboard shortcut focus); all state lives in <see cref="ShellViewModel"/>.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MetricsHub _hub;
    private readonly HudConfigStore _hud;
    private readonly TrayService _tray;
    private readonly GameBoostService _boost;
    private IInputElement? _focusBefore;
    private readonly string _placeFile;
    private bool _exiting;

    public MainWindow(ShellViewModel viewModel, MetricsHub hub, HudConfigStore hud, TrayService tray, GameBoostService boost, IAppPaths paths, WidgetData quick)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _hud = hud ?? throw new ArgumentNullException(nameof(hud));
        _tray = tray ?? throw new ArgumentNullException(nameof(tray));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        InitializeComponent();
        DataContext = viewModel;
        QuickPlay.DataContext = quick;
        // A low window keeps its room for the pages.
        SizeChanged += (_, e) => QuickPlay.Visibility = e.NewSize.Height < 720 ? Visibility.Collapsed : Visibility.Visible;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.RailIndex))
            {
                MoveMarks(viewModel.RailIndex, true);
            }
        };
        MoveMarks(viewModel.RailIndex, false);
        var clock = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
        clock.Tick += (_, _) => quick.Tick();
        clock.Start();
        Activated += (_, _) => { SyncMotion(); WindowEffects.SetEdge(this, true); };
        Deactivated += (_, _) => { SyncMotion(); WindowEffects.SetEdge(this, false); };
        IsVisibleChanged += (_, _) => UpdateForWindowState();
        boost.StateChanged += (_, _) => SyncMotion();
        FitToWorkArea();
        _placeFile = System.IO.Path.Combine(paths.ConfigurationDirectory, "window.json");
        RestorePlace();

        SourceInitialized += (_, _) =>
        {
            WindowEffects.Apply(this);
            (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(WindowProc);
        };
        StateChanged += (_, _) => UpdateForWindowState();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>Starts at 1440 × 900 but never larger than the screen's usable area (e.g. on 1366 × 768 laptops).</summary>
    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
    }

    private sealed record Place(double Left, double Top, double Width, double Height, bool Maximized);

    /// <summary>Opens where the window was closed last time, as long as that place is still on a screen.</summary>
    private void RestorePlace()
    {
        try
        {
            if (!System.IO.File.Exists(_placeFile) || System.Text.Json.JsonSerializer.Deserialize<Place>(System.IO.File.ReadAllText(_placeFile)) is not { } place)
            {
                return;
            }

            var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var titleBar = new Rect(place.Left, place.Top, Math.Max(place.Width, 1), 48);
            titleBar.Intersect(screens);
            if (titleBar.IsEmpty || titleBar.Width < 200 || titleBar.Height < 40)
            {
                return;
            }

            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top) = (place.Left, place.Top);
            Width = Math.Clamp(place.Width, MinWidth, screens.Width);
            Height = Math.Clamp(place.Height, MinHeight, screens.Height);
            WindowState = place.Maximized ? WindowState.Maximized : WindowState.Normal;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        {
            // The window opens in the middle of the screen instead.
        }
    }

    private void SavePlace()
    {
        var bounds = RestoreBounds;
        if (bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top))
        {
            return;
        }

        try
        {
            System.IO.File.WriteAllText(_placeFile, System.Text.Json.JsonSerializer.Serialize(new Place(bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == WindowState.Maximized)));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // Only the window's place is lost.
        }
    }

    private void UpdateForWindowState()
    {
        // Sampling and motion stop while the window is not in use, unless the overlay or a widget needs readings.
        _hub.WindowInUse = IsVisible && WindowState != WindowState.Minimized;
        SyncMotion();
        if (!_hub.WindowInUse)
        {
            return;
        }

        var maximized = WindowState == WindowState.Maximized;

        // WM_GETMINMAXINFO below makes a maximized window exactly fill the screen's usable area (taskbar excluded),
        // so no padding guesswork is needed at any display scaling.
        RootBorder.Margin = new Thickness(0);
        RootBorder.BorderThickness = maximized ? new Thickness(0) : new Thickness(1);
        MaximizeIcon.IconKey = maximized ? "Icon.RestoreWindow" : "Icon.Maximize";
        MaximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
    }

    /// <summary>Closes for real, even when the overlay or a widget would keep avgstef in the notification area.</summary>
    public void Exit()
    {
        _exiting = true;
        Close();
    }

    /// <summary>Brings the window back from the notification area or from behind other windows.</summary>
    public void Reopen()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this);
        }

        Activate();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        SavePlace();
        if (!_exiting && _hud.Current.NeedsBackground)
        {
            e.Cancel = true;
            Hide();
            _tray.ExplainHiding();
        }

        base.OnClosing(e);
    }

    /// <summary>Set by the screenshot tool, whose window never gets the focus.</summary>
    internal bool AlwaysMove { get; set; }

    /// <summary>The light behind the chosen place glides to the next one.</summary>
    private void MoveMarks(int index, bool animate)
    {
        const double step = 42;
        var time = MotionSettings.Scale(TimeSpan.FromMilliseconds(animate && MotionSettings.AnimationsEnabled ? 340 : 1));
        var ease = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        if (index >= 0)
        {
            RailMark.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(index * step, time) { EasingFunction = ease });
        }

        RailMark.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(index >= 0 ? 1 : 0, time));
        SettingsMark.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(index >= 0 ? 0 : 1, time));
    }

    /// <summary>Nothing moves by itself while the window is minimized or closed, or while a game runs.</summary>
    private void SyncMotion() => Pulse.IsSuspended = !AlwaysMove && (!IsVisible || WindowState == WindowState.Minimized || _boost.IsGameRunning);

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

    /// <summary>The question takes the keyboard, so Tab, Enter and Escape answer it and not the page behind it.</summary>
    private void OnConfirmationVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            _focusBefore = Keyboard.FocusedElement;
            Dispatcher.BeginInvoke(() => ConfirmCancel.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
        else
        {
            _focusBefore?.Focus();
            _focusBefore = null;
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
