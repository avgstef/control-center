using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using avgstef.App.Services;
using avgstef.App.Views;
using avgstef.Core.Gaming;
using avgstef.Core.Hud;
using avgstef.Modules.Gaming;
using avgstef.Resources.Controls;
using CommunityToolkit.Mvvm.ComponentModel;

namespace avgstef.App.Hud;

/// <summary>One figure in the overlay.</summary>
public sealed class OverlayItem(OverlayMetric metric) : ObservableObject
{
    private string _value = "–";
    private double _percent;
    private bool _isHot;

    public OverlayMetric Metric { get; } = metric;

    public string Short { get; } = metric switch
    {
        OverlayMetric.GraphicsLoad => "GPU",
        OverlayMetric.GraphicsTemperature => "TEMP",
        OverlayMetric.ProcessorLoad => "CPU",
        OverlayMetric.Memory => "RAM",
        OverlayMetric.Ping => "PING",
        OverlayMetric.SessionTime => "TIME",
        OverlayMetric.Frames => "FPS",
        OverlayMetric.Lows => "1% LOW",
        _ => "CLOCK",
    };

    public string Name { get; } = NameOf(metric);

    public string Value { get => _value; private set => SetProperty(ref _value, value); }

    /// <summary>0…100 for the bar style.</summary>
    public double Percent { get => _percent; private set { if (SetProperty(ref _percent, value)) { OnPropertyChanged(nameof(BarHeight)); } } }

    public double BarHeight => 4 + (_percent * 0.92);

    /// <summary>True when the figure is at its limit, so it stands out.</summary>
    public bool IsHot { get => _isHot; private set => SetProperty(ref _isHot, value); }

    public static string NameOf(OverlayMetric metric) => metric switch
    {
        OverlayMetric.GraphicsLoad => "Graphics load",
        OverlayMetric.GraphicsTemperature => "Graphics temperature",
        OverlayMetric.ProcessorLoad => "Processor load",
        OverlayMetric.Memory => "Memory",
        OverlayMetric.Ping => "Ping",
        OverlayMetric.SessionTime => "Time played",
        OverlayMetric.Frames => "FPS",
        OverlayMetric.Lows => "1% low FPS",
        _ => "Clock",
    };

    public void Update(MetricsSnapshot now, DateTimeOffset clock)
    {
        var culture = CultureInfo.CurrentCulture;
        var (number, text, limit) = Metric switch
        {
            OverlayMetric.GraphicsLoad => (now.Gpu, now.Gpu is { } g ? g.ToString("0", culture) + "%" : null, 95.0),
            OverlayMetric.GraphicsTemperature => (now.GpuTemperature, now.GpuTemperature is { } t ? t.ToString("0", culture) + "°" : null, 83.0),
            OverlayMetric.ProcessorLoad => (now.Cpu, now.Cpu is { } c ? c.ToString("0", culture) + "%" : null, 95.0),
            OverlayMetric.Memory => (now.MemoryPercent, now.MemoryPercent is { } m ? m.ToString("0", culture) + "%" : null, 92.0),
            OverlayMetric.Ping => (now.Ping, now.Ping is { } p ? p.ToString("0", culture) + " ms" : null, 100.0),
            OverlayMetric.Frames => (now.Frames / 2.4, now.Frames is { } f ? f.ToString("0", culture) : null, double.MaxValue),
            OverlayMetric.Lows => (now.Lows / 2.4, now.Lows is { } l ? l.ToString("0", culture) : null, double.MaxValue),
            OverlayMetric.SessionTime => (now.Session?.TotalMinutes % 60 / 0.6, now.Session is { } s ? $"{(int)s.TotalHours}:{s.Minutes:00}" : null, double.MaxValue),
            _ => ((double?)(clock.Minute / 0.6), clock.ToString("t", culture), double.MaxValue),
        };
        Value = text ?? "–";
        Percent = Math.Clamp(number ?? 0, 0, 100);
        IsHot = number >= limit;
    }
}

/// <summary>What the overlay shows. The preview on the Overlay page and the real overlay use the same data and the same view.</summary>
public sealed class OverlayData : ObservableObject
{
    private OverlayStyle _style;
    private double _graph = double.NaN;

    public ObservableCollection<OverlayItem> Items { get; } = [];

    public OverlayStyle Style { get => _style; set => SetProperty(ref _style, value); }

    /// <summary>Graphics load for the line in the panel style.</summary>
    public double Graph { get => _graph; private set => SetProperty(ref _graph, value); }

    public void Show(IReadOnlyList<OverlayMetric> metrics)
    {
        if (Items.Select(i => i.Metric).SequenceEqual(metrics))
        {
            return;
        }

        var known = Items.ToDictionary(i => i.Metric);
        Items.Clear();
        foreach (var metric in metrics)
        {
            Items.Add(known.TryGetValue(metric, out var item) ? item : new OverlayItem(metric));
        }
    }

    public void Update(MetricsSnapshot now, DateTimeOffset clock)
    {
        foreach (var item in Items)
        {
            item.Update(now, clock);
        }

        Graph = now.Gpu ?? now.Cpu ?? double.NaN;
    }
}

/// <summary>Shows the overlay window on top of the game and keeps it in the chosen corner.</summary>
public sealed class OverlayService : IDisposable, IMatchPausable
{
    private bool _isPaused;

    private const double Margin = 24;

    private readonly HudConfigStore _config;
    private readonly MetricsHub _hub;
    private readonly GameBoostService _boost;
    private readonly FrameService _frames;
    private readonly TimeProvider _time;
    private Window? _window;
    private IDisposable? _readings;
    private IDisposable? _counting;
    private DispatcherTimer? _onTop;
    private bool _isAway;

    public OverlayService(HudConfigStore config, MetricsHub hub, GameBoostService boost, FrameService frames, TimeProvider time)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public OverlayData Data { get; } = new();

    public void Start()
    {
        _config.Changed += (_, _) => Apply();
        _boost.StateChanged += (_, _) => Apply();
        _hub.Updated += (_, _) => Data.Update(_hub.Latest, _time.GetLocalNow());
        Apply();
    }

    /// <summary>Hidden for a clean match, without touching the user's switch.</summary>
    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            _isPaused = value;
            Apply();
        }
    }

    public void Toggle() => _config.Update(c => c.Overlay.Enabled = !c.Overlay.Enabled);

    public void Dispose()
    {
        Hide();
    }

    private void Apply()
    {
        var overlay = _config.Current.Overlay;
        Data.Style = overlay.Style;
        Data.Show(overlay.Metrics);
        Data.Update(_hub.Latest, _time.GetLocalNow());
        if (_isPaused || !overlay.Enabled || overlay.Metrics.Count == 0 || (overlay.OnlyInGames && !_boost.IsGameRunning))
        {
            Hide();
            return;
        }

        // Ask again whenever the choice of figures changes, because ping costs a little network traffic.
        var next = _hub.Use(inBackground: true, ping: overlay.Metrics.Contains(OverlayMetric.Ping));
        _readings?.Dispose();
        _readings = next;
        var counting = overlay.Metrics.Exists(m => m is OverlayMetric.Frames or OverlayMetric.Lows) ? _frames.Use() : null;
        _counting?.Dispose();
        _counting = counting;
        if (_window is null)
        {
            _window = HudWindows.Create(new OverlayContent { DataContext = Data, Margin = new Thickness(18) }, topmost: true);
            HudWindows.MakeClickThrough(_window);
            _window.SizeChanged += (_, _) => Place(false);
            _window.Opacity = 0;
            _window.Show();
            _onTop = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            _onTop.Tick += (_, _) =>
            {
                if (_window is { } window)
                {
                    // A game can change the resolution after it started, so the corner is checked as well.
                    HudWindows.BringToTop(window);
                    Place(false);
                }
            };
            _onTop.Start();
            Place(false);
        }
        else
        {
            Place(true);
        }

        _window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(overlay.Strength / 100.0, TimeSpan.FromMilliseconds(220)));
    }

    private void Place(bool animate)
    {
        if (_window is null)
        {
            return;
        }

        var corner = _config.Current.Overlay.Corner;
        // The window has an 18 px border for the glow, so it moves that much closer to the edge.
        const double edge = Margin - 18;
        var isLeft = corner is OverlayCorner.TopLeft or OverlayCorner.BottomLeft;
        var isTop = corner is OverlayCorner.TopLeft or OverlayCorner.TopRight;
        if (GameScreen.Find(_boost) is { } other)
        {
            var size = HudWindows.BringTo(_window, other);
            var place = other.Area.Corner(isLeft, isTop, size.Width, size.Height, (int)Math.Round(edge * System.Windows.Media.VisualTreeHelper.GetDpi(_window).DpiScaleX));
            if ((size.Left, size.Top) != place)
            {
                HudWindows.MoveTo(_window, place.X, place.Y);
            }

            _isAway = true;
            return;
        }

        if (_isAway)
        {
            _isAway = false;
            animate = false;
            HudWindows.MoveTo(_window, 0, 0);
        }

        // A game covers the whole screen; on the desktop the overlay stays clear of the taskbar.
        var area = _boost.IsGameRunning ? new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) : SystemParameters.WorkArea;
        var left = isLeft ? area.Left + edge : area.Right - _window.ActualWidth - edge;
        var top = isTop ? area.Top + edge : area.Bottom - _window.ActualHeight - edge;
        WindowMotion.MoveTo(_window, left, top, animate);
    }

    private void Hide()
    {
        _onTop?.Stop();
        _onTop = null;
        _readings?.Dispose();
        _readings = null;
        _counting?.Dispose();
        _counting = null;
        _window?.Close();
        _window = null;
    }
}

/// <summary>Glides a window to a place and lets go of it afterwards, so it can be dragged or moved again.</summary>
internal static class WindowMotion
{
    public static void MoveTo(Window window, double left, double top, bool animate)
    {
        if (!animate || !MotionSettings.AnimationsEnabled || double.IsNaN(window.Left) || double.IsNaN(window.Top))
        {
            window.BeginAnimation(Window.LeftProperty, null);
            window.BeginAnimation(Window.TopProperty, null);
            window.Left = left;
            window.Top = top;
            return;
        }

        Glide(window, Window.LeftProperty, window.Left, left);
        Glide(window, Window.TopProperty, window.Top, top);
    }

    private static void Glide(Window window, DependencyProperty property, double from, double to)
    {
        var animation = new DoubleAnimation(from, to, MotionSettings.Scale(TimeSpan.FromMilliseconds(180)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        window.SetValue(property, to);
        window.BeginAnimation(property, animation);
    }
}
