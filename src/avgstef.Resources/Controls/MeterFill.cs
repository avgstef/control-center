using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>
/// The bar of a meter. It fills when the page opens and glides to every new value. A value that changes many times a second,
/// such as the trigger of a controller, is followed at once.
/// </summary>
public sealed class MeterFill : FrameworkElement
{
    private const double Live = 0.15;

    public static readonly DependencyProperty ValueProperty = Number(nameof(Value), 0);

    public static readonly DependencyProperty MinimumProperty = Number(nameof(Minimum), 0);

    public static readonly DependencyProperty MaximumProperty = Number(nameof(Maximum), 100);

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(MeterFill), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(MeterFill), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>How much of the bar is filled right now, 0 to 1.</summary>
    public static readonly DependencyProperty ShownProperty = DependencyProperty.Register(nameof(Shown), typeof(double), typeof(MeterFill), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private long _changed;

    public MeterFill()
    {
        SnapsToDevicePixels = true;
        Loaded += (_, _) => Go(700, 0);
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }

    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    /// <summary>How much of the bar should be filled.</summary>
    public double Share => Maximum > Minimum && double.IsFinite(Value) ? Math.Clamp((Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;

    private static DependencyProperty Number(string name, double start)
        => DependencyProperty.Register(name, typeof(double), typeof(MeterFill), new PropertyMetadata(start, (d, _) => ((MeterFill)d).OnValueChanged()));

    private void OnValueChanged()
    {
        if (!IsLoaded)
        {
            return;
        }

        var now = Environment.TickCount64;
        var isLive = now - _changed < Live * 1000;
        _changed = now;
        Go(isLive ? 0 : 280, null);
    }

    private void Go(double milliseconds, double? from)
    {
        if (milliseconds <= 0 || !MotionSettings.CanMove)
        {
            BeginAnimation(ShownProperty, null);
            Shown = Share;
            return;
        }

        var start = from ?? Shown;
        Shown = Share;
        BeginAnimation(ShownProperty, new DoubleAnimation(start, Share, MotionSettings.Scale(TimeSpan.FromMilliseconds(milliseconds))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var round = Math.Min(3, height / 2);
        drawingContext.DrawRoundedRectangle(Track, null, new Rect(0, 0, width, height), round, round);
        if (Shown > 0.001)
        {
            drawingContext.DrawRoundedRectangle(Fill, null, new Rect(0, 0, Math.Clamp(width * Shown, Math.Min(width, height), width), height), round, round);
        }
    }
}
