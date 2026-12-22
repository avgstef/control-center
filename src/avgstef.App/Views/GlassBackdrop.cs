using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using avgstef.Resources.Controls;

namespace avgstef.App.Views;

/// <summary>
/// The window's glass: the desktop wallpaper, strongly blurred and exactly where it is behind the window. avgstef draws it
/// itself, so it also works where Windows' transparency effects are turned off or removed.
/// </summary>
public sealed class GlassBackdrop : FrameworkElement
{
    private const int BlurWidth = 384;
    private Window? _window;
    private BitmapSource? _wallpaper;
    private int _loads;

    public GlassBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>True once the wallpaper is shown.</summary>
    public bool HasWallpaper => _wallpaper is not null;

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (_wallpaper is not { } picture || PresentationSource.FromVisual(this) is not HwndSource source || Screen(source.Handle) is not { } screen)
        {
            return;
        }

        var (from, to) = (PointFromScreen(screen.TopLeft), PointFromScreen(screen.BottomRight));
        var scale = Math.Max((to.X - from.X) / picture.PixelWidth, (to.Y - from.Y) / picture.PixelHeight);
        var (width, height) = (picture.PixelWidth * scale, picture.PixelHeight * scale);
        drawingContext.DrawImage(picture, new Rect(((from.X + to.X) - width) / 2, ((from.Y + to.Y) - height) / 2, width, height));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _window = Window.GetWindow(this);
        if (_window is not null)
        {
            _window.LocationChanged += OnMoved;
            _window.SizeChanged += OnMoved;
        }

        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        _ = LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_window is not null)
        {
            _window.LocationChanged -= OnMoved;
            _window.SizeChanged -= OnMoved;
        }

        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
    }

    private void OnMoved(object? sender, EventArgs e) => InvalidateVisual();

    private void OnPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category == Microsoft.Win32.UserPreferenceCategory.Desktop)
        {
            Dispatcher.BeginInvoke(() => _ = LoadAsync());
        }
    }

    private async Task LoadAsync()
    {
        var load = ++_loads;
        var picture = await Task.Run(Read);
        if (load == _loads)
        {
            _wallpaper = picture;
            InvalidateVisual();
        }
    }

    private static BitmapSource? Read()
    {
        var copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        var path = new System.Text.StringBuilder(1024);
        _ = SystemParametersInfo(0x73, path.Capacity, path, 0);
        foreach (var file in new[] { path.ToString(), copy })
        {
            try
            {
                if (File.Exists(file))
                {
                    return Blur(file);
                }
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or COMException)
            {
                // The next place is tried; without a picture the window is simply dark.
            }
        }

        return null;
    }

    private static BitmapSource Blur(string file)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.DecodePixelWidth = BlurWidth;
        using (var stream = File.OpenRead(file))
        {
            image.StreamSource = stream;
            image.EndInit();
        }

        var source = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
        var (width, height) = (source.PixelWidth, source.PixelHeight);
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);
        SoftPicture.Blur(pixels, width, height, 13);
        SoftPicture.Limit(pixels, 105);
        SoftPicture.Saturate(pixels, 1.2);
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        result.Freeze();
        return result;
    }

    private static Rect? Screen(IntPtr window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(window, 2), ref info) ? new Rect(info.Left, info.Top, info.Right - info.Left, info.Bottom - info.Top) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int WorkLeft;
        public int WorkTop;
        public int WorkRight;
        public int WorkBottom;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(int action, int size, System.Text.StringBuilder value, int flags);
}
