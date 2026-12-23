using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>
/// One shared frame clock for everything that moves by itself. It only runs while something needs it, and the app
/// suspends it when the window is not in use or a game runs, so avgstef never takes frames away from a game.
/// </summary>
public static class Pulse
{
    private const double MinimumStep = 0.015;

    private static readonly List<ILive> Subscribers = [];
    private static TimeSpan _last;
    private static bool _hooked;
    private static bool _suspended;

    public static bool IsSuspended
    {
        get => _suspended;
        set
        {
            _suspended = value;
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
        var run = !_suspended && Subscribers.Count > 0;
        if (run == _hooked)
        {
            return;
        }

        _hooked = run;
        if (run)
        {
            _last = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnRendering;
        }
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
        if (step < MinimumStep || !MotionSettings.AnimationsEnabled)
        {
            return;
        }

        _last = now;
        step = Math.Min(step, 0.1);
        for (var i = Subscribers.Count - 1; i >= 0; i--)
        {
            if (i < Subscribers.Count)
            {
                Subscribers[i].Advance(step);
            }
        }
    }
}

internal interface ILive
{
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

    void ILive.Advance(double seconds) => Advance(seconds);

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
