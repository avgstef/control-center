using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>A round scope whose beam sweeps while <see cref="IsScanning"/>; each finding lights up as a dot.</summary>
public sealed class Radar : LiveElement
{
    private const int BeamSlices = 26;
    private static readonly (double Angle, double Distance)[] Places = [(215, 0.7), (320, 0.72), (70, 0.68), (150, 0.55), (20, 0.5), (270, 0.42)];

    public static readonly DependencyProperty IsScanningProperty = DependencyProperty.Register(
        nameof(IsScanning), typeof(bool), typeof(Radar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FindingsProperty = DependencyProperty.Register(
        nameof(Findings), typeof(int), typeof(Radar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Color), typeof(Radar), new FrameworkPropertyMetadata(Color.FromRgb(0x19, 0xE3, 0xFF), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FindingColorProperty = DependencyProperty.Register(
        nameof(FindingColor), typeof(Color), typeof(Radar), new FrameworkPropertyMetadata(Color.FromRgb(0xFF, 0x7A, 0x1A), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GlowStrengthProperty = DependencyProperty.Register(
        nameof(GlowStrength), typeof(double), typeof(Radar), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _angle;
    private double _halo = 0.3;
    private double _time;

    public Radar() => IsHitTestVisible = false;

    public bool IsScanning { get => (bool)GetValue(IsScanningProperty); set => SetValue(IsScanningProperty, value); }

    public int Findings { get => (int)GetValue(FindingsProperty); set => SetValue(FindingsProperty, value); }

    public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    public Color FindingColor { get => (Color)GetValue(FindingColorProperty); set => SetValue(FindingColorProperty, value); }

    public double GlowStrength { get => (double)GetValue(GlowStrengthProperty); set => SetValue(GlowStrengthProperty, value); }

    protected override void Advance(double seconds)
    {
        _time += seconds;
        _angle = (_angle + (210 * seconds)) % 360;
        _halo += ((IsScanning ? 0.6 : 0.3) - _halo) * Math.Min(1, seconds * 3);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size * 0.42;
        drawingContext.DrawEllipse(Glow(Color, _halo * GlowStrength), null, center, size * 0.5, size * 0.5);
        drawingContext.DrawEllipse(Solid(Color.FromRgb(0x08, 0x12, 0x1A)), null, center, radius, radius);
        if (IsScanning)
        {
            for (var i = 0; i < BeamSlices; i++)
            {
                drawingContext.DrawGeometry(Solid(Color, 0.55 * Math.Pow(1 - ((double)i / BeamSlices), 1.6)), null, Slice(center, radius, _angle - (i * 4), 4.4));
            }
        }

        drawingContext.DrawEllipse(null, new Pen(Solid(Color, 0.3), 1.5), center, radius * 0.67, radius * 0.67);
        drawingContext.DrawEllipse(null, new Pen(Solid(Color, 0.3), 1.5), center, radius * 0.34, radius * 0.34);
        drawingContext.DrawEllipse(null, new Pen(Solid(Color, 0.18), 9), center, radius, radius);
        drawingContext.DrawEllipse(null, new Pen(Solid(Color), 2.5), center, radius, radius);

        for (var i = 0; i < Math.Min(Findings, Places.Length); i++)
        {
            var a = Places[i].Angle * Math.PI / 180;
            var point = new Point(center.X + (radius * Places[i].Distance * Math.Cos(a)), center.Y + (radius * Places[i].Distance * Math.Sin(a)));
            var pulse = 24 + (Math.Sin((_time * 3) + i) * 4);
            drawingContext.DrawEllipse(Glow(FindingColor, 0.7), null, point, pulse, pulse);
            drawingContext.DrawEllipse(Solid(FindingColor), null, point, 7.5, 7.5);
        }
    }

    private static StreamGeometry Slice(Point center, double radius, double angle, double width)
    {
        Point At(double degrees) => new(center.X + (radius * Math.Cos(degrees * Math.PI / 180)), center.Y + (radius * Math.Sin(degrees * Math.PI / 180)));
        var slice = new StreamGeometry();
        using (var context = slice.Open())
        {
            context.BeginFigure(center, true, true);
            context.LineTo(At(angle - width), false, false);
            context.ArcTo(At(angle), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
        }

        slice.Freeze();
        return slice;
    }
}
