using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace avgstef.Resources.Controls;

/// <summary>
/// One shared clock for everything that moves by itself. It only runs while something needs it, only as fast as the quickest
/// one needs it, and the app suspends it when the window is not in use or a game runs, so avgstef never takes frames away
/// from a game.
/// </summary>
public static class Pulse
{
    private const double MinimumStep = 0.015;

    private static readonly List<ILive> Subscribers = [];
    private static readonly Stopwatch Watch = new();
    private static DispatcherTimer? _timer;
    private static TimeSpan _last;
    private static bool _hooked;
    private static bool _suspended;
    private static bool _byHand;

    public static bool IsSuspended
    {
        get => _suspended;
        set
        {
            _suspended = value;
            Update();
        }
    }

    /// <summary>For recordings: nothing moves by itself any more, only with <see cref="Step"/>.</summary>
    public static bool IsByHand
    {
        get => _byHand;
        set
        {
            _byHand = value;
            Update();
        }
    }

    internal static void Add(ILive element)
    {
        if (!Subscribers.Contains(element))
        {
            Subscribers.Add(element);
        }

        Update();
    }

    internal static void Remove(ILive element)
    {
        Subscribers.Remove(element);
        Update();
    }

    private static void Update()
    {
        var run = !_suspended && !_byHand && Subscribers.Count > 0;
        var interval = run ? Subscribers.Min(s => s.Interval) : 0;

        // Listening to every frame keeps Windows drawing all the time. A slow light or a graph does not need that.
        var everyFrame = run && interval <= MinimumStep;
        if (everyFrame != _hooked)
        {
            _hooked = everyFrame;
            _last = TimeSpan.Zero;
            if (everyFrame)
            {
                CompositionTarget.Rendering += OnRendering;
            }
            else
            {
                CompositionTarget.Rendering -= OnRendering;
            }
        }

        if (!run || everyFrame)
        {
            _timer?.Stop();
            return;
        }

        _timer ??= CreateTimer();
        if (!_timer.IsEnabled || Math.Abs(_timer.Interval.TotalSeconds - interval) > 0.001)
        {
            _timer.Interval = TimeSpan.FromSeconds(interval);
            _timer.Start();
            Watch.Restart();
        }
    }

    private static DispatcherTimer CreateTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Render);
        timer.Tick += (_, _) =>
        {
            var seconds = Watch.Elapsed.TotalSeconds;
            Watch.Restart();
            Advance(seconds);
        };
        return timer;
    }

    /// <summary>Moves everything on by hand, for recordings.</summary>
    public static void Step(double seconds)
    {
        foreach (var element in Subscribers.ToList())
        {
            element.Advance(seconds);
        }
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_last == TimeSpan.Zero)
        {
            _last = now;
            return;
        }

        var step = (now - _last).TotalSeconds;
        if (step >= MinimumStep)
        {
            _last = now;
            Advance(step);
        }
    }

    private static void Advance(double seconds)
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        // After a pause things go on where they were instead of jumping.
        seconds = Math.Min(seconds, 0.15);
        for (var i = Subscribers.Count - 1; i >= 0; i--)
        {
            if (i < Subscribers.Count)
            {
                Subscribers[i].Advance(seconds);
            }
        }
    }
}

internal interface ILive
{
    /// <summary>Seconds between two pictures; 0 for every frame of the screen.</summary>
    double Interval { get; }

    void Advance(double seconds);
}

/// <summary>A drawn element that moves by itself while it is visible.</summary>
public abstract class LiveElement : FrameworkElement, ILive
{
    protected LiveElement()
    {
        Loaded += (_, _) => Sync();
        Unloaded += (_, _) => Pulse.Remove(this);
        IsVisibleChanged += (_, _) => Sync();
    }

    double ILive.Interval => Interval;

    void ILive.Advance(double seconds) => Advance(seconds);

    /// <summary>Seconds between two pictures. Slow things look the same with fewer.</summary>
    protected virtual double Interval => 0;

    protected abstract void Advance(double seconds);

    protected static SolidColorBrush Solid(Color color, double alpha = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(color.A * alpha, 0, 255), color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    protected static RadialGradientBrush Glow(Color color, double alpha)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), color.R, color.G, color.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Clamp(alpha * 110, 0, 255), color.R, color.G, color.B), 0.45));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
        brush.Freeze();
        return brush;
    }

    protected static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        255,
        (byte)(a.R + ((b.R - a.R) * t)),
        (byte)(a.G + ((b.G - a.G) * t)),
        (byte)(a.B + ((b.B - a.B) * t)));

    private void Sync()
    {
        if (IsLoaded && IsVisible)
        {
            Pulse.Add(this);
        }
        else
        {
            Pulse.Remove(this);
        }
    }
}
