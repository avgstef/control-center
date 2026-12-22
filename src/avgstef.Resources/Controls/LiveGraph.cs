using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>A glowing line that scrolls smoothly and takes in <see cref="Value"/> as it goes. Only real readings are drawn.</summary>
public sealed class LiveGraph : LiveElement
{
    private const int PointCount = 18;
    private const double StepSeconds = 0.8;

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(LiveGraph), new PropertyMetadata(double.NaN));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(LiveGraph), new PropertyMetadata(100.0));

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Color), typeof(LiveGraph), new FrameworkPropertyMetadata(Color.FromRgb(0x19, 0xE3, 0xFF), FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly List<double> _points = [];
    private double _phase;

    public LiveGraph()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    /// <summary>The newest reading; NaN when there is none.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    /// <summary>Starts the line with known history, oldest first.</summary>
    public void Seed(IEnumerable<double> values)
    {
        _points.Clear();
        _points.AddRange(values.TakeLast(PointCount));
        InvalidateVisual();
    }

    protected override void Advance(double seconds)
    {
        if (double.IsNaN(Value))
        {
            return;
        }

        if (_points.Count == 0)
        {
            _points.AddRange(Enumerable.Repeat(Value, PointCount));
        }

        _phase += seconds / StepSeconds;
        while (_phase >= 1)
        {
            _phase -= 1;
            _points.Add(Value);
            if (_points.Count > PointCount)
            {
                _points.RemoveAt(0);
            }
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        if (width <= 0 || height <= 0 || _points.Count < 3)
        {
            return;
        }

        var step = width / (PointCount - 3);
        var offset = PointCount - _points.Count;
        var maximum = Maximum <= 0 ? 1 : Maximum;
        Point At(int i) => new(((i + offset - _phase) * step) - step, height - 5 - (Math.Clamp(_points[i] / maximum, 0, 1) * (height - 10)));

        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(At(0), false, false);
            for (var i = 1; i < _points.Count - 1; i++)
            {
                var (a, b) = (At(i), At(i + 1));
                context.QuadraticBezierTo(a, new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), true, true);
            }
        }

        line.Freeze();
        drawingContext.DrawGeometry(null, new Pen(Solid(Color, 0.10), 10) { LineJoin = PenLineJoin.Round }, line);
        drawingContext.DrawGeometry(null, new Pen(Solid(Color, 0.22), 5) { LineJoin = PenLineJoin.Round }, line);
        drawingContext.DrawGeometry(null, new Pen(Solid(Color), 2) { LineJoin = PenLineJoin.Round }, line);
    }
}
