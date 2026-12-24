using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>
/// A lightweight live line chart. Assign a new array to <see cref="Values"/> to redraw.
/// Values are plotted oldest-to-newest, right-aligned so the newest point is always at the right edge. A new value pushes the
/// line to the left instead of replacing it.
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Sparkline)d).Push()));

    // How much of the newest step is still to come: 1 right after a new value, then 0.
    private static readonly DependencyProperty ShiftProperty = DependencyProperty.Register(
        "Shift", typeof(double), typeof(Sparkline), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CapacityProperty = DependencyProperty.Register(
        nameof(Capacity), typeof(int), typeof(Sparkline),
        new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Fixed maximum of the Y axis. Use NaN to scale to the largest value.</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridLineBrushProperty = DependencyProperty.Register(
        nameof(GridLineBrush), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public int Capacity
    {
        get => (int)GetValue(CapacityProperty);
        set => SetValue(CapacityProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? GridLineBrush
    {
        get => (Brush?)GetValue(GridLineBrushProperty);
        set => SetValue(GridLineBrushProperty, value);
    }

    private void Push()
    {
        if (IsLoaded && MotionSettings.CanMove && Values is { Count: > 2 })
        {
            BeginAnimation(ShiftProperty, new DoubleAnimation(1, 0, MotionSettings.Scale(TimeSpan.FromMilliseconds(450))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // Transparent background keeps the whole area hit-testable for tooltips.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        if (GridLineBrush is { } gridBrush)
        {
            var gridPen = new Pen(gridBrush, 1) { DashStyle = DashStyles.Dot };
            gridPen.Freeze();
            for (var i = 1; i <= 3; i++)
            {
                var y = Math.Round(height * i / 4) + 0.5;
                drawingContext.DrawLine(gridPen, new Point(0, y), new Point(width, y));
            }
        }

        var values = Values;
        if (values is null || values.Count < 2)
        {
            return;
        }

        var capacity = Math.Max(Capacity, values.Count);
        var max = double.IsNaN(Maximum) ? values.Max() : Maximum;
        if (max <= 0)
        {
            max = 1;
        }

        var step = width / (capacity - 1);
        var startX = width - (step * (values.Count - 1));
        var shift = Math.Clamp((double)GetValue(ShiftProperty), 0, 1);
        var newest = values.Count - 1;
        const double padding = 2;
        var plotHeight = height - (padding * 2);

        Point PointAt(int index)
        {
            // The newest point grows out of the one before it, at the right edge.
            var value = index == newest ? values[index] + ((values[index - 1] - values[index]) * shift) : values[index];
            var normalized = Math.Clamp(value / max, 0, 1);
            return new Point(index == newest ? width : Math.Min(width, startX + ((index + shift) * step)), padding + (plotHeight * (1 - normalized)));
        }

        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(PointAt(0), isFilled: false, isClosed: false);
            for (var i = 1; i < values.Count; i++)
            {
                context.LineTo(PointAt(i), isStroked: true, isSmoothJoin: true);
            }
        }

        line.Freeze();

        if (Fill is { } fill)
        {
            var area = new StreamGeometry();
            using (var context = area.Open())
            {
                context.BeginFigure(new Point(startX + (shift * step), height), isFilled: true, isClosed: true);
                for (var i = 0; i < values.Count; i++)
                {
                    context.LineTo(PointAt(i), isStroked: false, isSmoothJoin: true);
                }

                context.LineTo(new Point(width, height), isStroked: false, isSmoothJoin: false);
            }

            area.Freeze();
            drawingContext.DrawGeometry(fill, null, area);
        }

        var pen = new Pen(Stroke ?? Brushes.White, 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        drawingContext.DrawGeometry(null, pen, line);

        // Highlight the newest reading.
        var last = PointAt(values.Count - 1);
        drawingContext.DrawEllipse(Stroke, null, last, 3, 3);
    }
}
