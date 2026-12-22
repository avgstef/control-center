using System.Windows;
using System.Windows.Media;

namespace avgstef.App.Views;

/// <summary>Bars that cross the screen at constant speed, drawn on every frame or only on every other one. Used by the blind test's warm-up.</summary>
public sealed class MotionSample : FrameworkElement
{
    private const double Speed = 900;
    private const double Spacing = 260;

    public static readonly DependencyProperty HalfFramesProperty = DependencyProperty.Register(nameof(HalfFrames), typeof(bool), typeof(MotionSample), new PropertyMetadata(false));

    private static readonly Brush Bar = Fill(0xFF, 0x19, 0xE3, 0xFF);
    private static readonly Brush Halo = Fill(0x38, 0x19, 0xE3, 0xFF);
    private static readonly Brush Mark = Fill(0xFF, 0xFF, 0x7A, 0x1A);

    private TimeSpan _last;
    private double _shift;
    private double _drawn;
    private bool _skip;

    public MotionSample()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Run();
        Loaded += (_, _) => Run();
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnFrame;
    }

    public bool HalfFrames { get => (bool)GetValue(HalfFramesProperty); set => SetValue(HalfFramesProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        for (var x = (_drawn % Spacing) - Spacing; x < ActualWidth + Spacing; x += Spacing)
        {
            drawingContext.DrawRoundedRectangle(Halo, null, new Rect(x - 8, 14, 32, ActualHeight - 28), 12, 12);
            drawingContext.DrawRoundedRectangle(Bar, null, new Rect(x, 22, 16, ActualHeight - 44), 6, 6);
            drawingContext.DrawEllipse(Mark, null, new Point(x + 138, ActualHeight / 2), 15, 15);
        }
    }

    private void Run()
    {
        CompositionTarget.Rendering -= OnFrame;
        if (IsVisible && IsLoaded)
        {
            _last = TimeSpan.Zero;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last)
        {
            return;
        }

        _shift += _last == TimeSpan.Zero ? 0 : (now - _last).TotalSeconds * Speed;
        _last = now;
        _skip = !_skip;
        if (HalfFrames && _skip)
        {
            return;
        }

        _drawn = _shift;
        InvalidateVisual();
    }

    private static Brush Fill(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
