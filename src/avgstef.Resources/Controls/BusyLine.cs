using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>A thin line on which a short piece runs while avgstef is working. It takes no room and is not there when nothing runs.</summary>
public sealed class BusyLine : LiveElement
{
    private const double Round = 1.3;

    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
        nameof(IsBusy), typeof(bool), typeof(BusyLine), new PropertyMetadata(false, (d, e) => ((BusyLine)d).Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Hidden));

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(BusyLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _time;

    public BusyLine()
    {
        Height = 2;
        IsHitTestVisible = false;
        ClipToBounds = true;
        Visibility = Visibility.Hidden;
        IsVisibleChanged += (_, _) => _time = 0;
    }

    public bool IsBusy { get => (bool)GetValue(IsBusyProperty); set => SetValue(IsBusyProperty, value); }

    public Brush? Brush { get => (Brush?)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    protected override void Advance(double seconds)
    {
        _time += Pulse.IsByHand ? seconds : seconds / MotionSettings.SpeedFactor;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        // Without animations the whole line stands there, which says the same.
        if (!MotionSettings.AnimationsEnabled)
        {
            drawingContext.DrawRectangle(Brush, null, new Rect(0, 0, ActualWidth, ActualHeight));
            return;
        }

        var at = _time / Round % 1;
        var ease = at * at * (3 - (2 * at));
        var length = ActualWidth * 0.28;
        drawingContext.DrawRectangle(Brush, null, new Rect((ease * (ActualWidth + length)) - length, 0, length, ActualHeight));
    }
}
