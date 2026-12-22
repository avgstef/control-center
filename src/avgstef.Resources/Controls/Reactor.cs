using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>Three nested hexagons that turn faster and glow brighter as <see cref="Level"/> rises from 0 to 3.</summary>
public sealed class Reactor : LiveElement
{
    private static readonly double[] Speeds = [8, 22, 60, 165];
    private static readonly double[] Halos = [0.16, 0.34, 0.62, 0.95];
    private static readonly double[] Sizes = [0.62, 0.78, 0.94, 1.12];

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(int), typeof(Reactor), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsRender, OnLevelChanged, (_, v) => Math.Clamp((int)v, 0, 3)));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Color), typeof(Reactor), new FrameworkPropertyMetadata(Color.FromRgb(0xFF, 0x7A, 0x1A), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Color), typeof(Reactor), new FrameworkPropertyMetadata(Color.FromRgb(0x19, 0xE3, 0xFF), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GlowStrengthProperty = DependencyProperty.Register(
        nameof(GlowStrength), typeof(double), typeof(Reactor), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _angle;
    private double _speed = Speeds[1];
    private double _halo = Halos[1];
    private double _size = Sizes[1];

    public Reactor() => IsHitTestVisible = false;

    public int Level { get => (int)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    public Color Accent { get => (Color)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    public Color Data { get => (Color)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    public double GlowStrength { get => (double)GetValue(GlowStrengthProperty); set => SetValue(GlowStrengthProperty, value); }

    protected override void Advance(double seconds)
    {
        var ease = Math.Min(1, seconds * 1.8);
        _speed += (Speeds[Level] - _speed) * ease;
        _halo += (Halos[Level] - _halo) * ease;
        _size += (Sizes[Level] - _size) * ease;
        _angle += _speed * seconds;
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
        var radius = size / 2;
        drawingContext.DrawEllipse(Glow(Accent, _halo * 0.75 * GlowStrength), null, center, radius * _size, radius * _size);
        Hexagon(drawingContext, center, radius * 0.86, Accent, 4.5, new DashStyle([32, 13], 0), _angle * 0.6);
        Hexagon(drawingContext, center, radius * 0.68, Data, 3.5, new DashStyle([26, 18], 0), -_angle);
        Hexagon(drawingContext, center, radius * 0.5, Mix(Accent, Colors.White, 0.3), 2.5, new DashStyle([7, 5], 0), _angle * 1.7);
    }

    private static void Hexagon(DrawingContext drawingContext, Point center, double radius, Color color, double thickness, DashStyle dash, double angle)
    {
        var hexagon = new StreamGeometry();
        using (var context = hexagon.Open())
        {
            for (var i = 0; i < 6; i++)
            {
                var a = ((i * 60) - 90) * Math.PI / 180;
                var point = new Point(center.X + (radius * Math.Cos(a)), center.Y + (radius * Math.Sin(a)));
                if (i == 0)
                {
                    context.BeginFigure(point, false, true);
                }
                else
                {
                    context.LineTo(point, true, true);
                }
            }
        }

        hexagon.Freeze();
        drawingContext.PushTransform(new RotateTransform(angle, center.X, center.Y));
        drawingContext.DrawGeometry(null, new Pen(Solid(color, 0.2), thickness * 3.4) { DashStyle = Scaled(dash, 3.4), DashCap = PenLineCap.Flat }, hexagon);
        drawingContext.DrawGeometry(null, new Pen(Solid(color), thickness) { DashStyle = dash, DashCap = PenLineCap.Flat }, hexagon);
        drawingContext.Pop();
    }

    // Dash lengths are multiples of the pen width, so a wider glow pen needs shorter multiples to line up.
    private static DashStyle Scaled(DashStyle dash, double factor) => new(dash.Dashes.Select(d => d / factor), 0);

    private static void OnLevelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            var reactor = (Reactor)d;
            (reactor._halo, reactor._size, reactor._speed) = (Halos[reactor.Level], Sizes[reactor.Level], Speeds[reactor.Level]);
        }
    }
}
