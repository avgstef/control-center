using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>A few large, soft lights in one colour that wander slowly. They are drawn once and only moved afterwards.</summary>
public sealed class AmbientLight : LiveElement
{
    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(Color), typeof(AmbientLight), new PropertyMetadata(Colors.Orange, (d, _) => ((AmbientLight)d).Draw()));

    public static readonly DependencyProperty StrengthProperty = DependencyProperty.Register(
        nameof(Strength), typeof(double), typeof(AmbientLight), new PropertyMetadata(1.0, (d, _) => ((AmbientLight)d).Draw()));

    /// <summary>Place and size as a share of the element, brightness, and how fast it wanders.</summary>
    private static readonly (double X, double Y, double Size, double Alpha, double Speed)[] Lights =
    [
        (0.02, 0.06, 0.46, 0.30, 0.11),
        (0.82, 0.02, 0.40, 0.17, 0.08),
        (0.58, 1.04, 0.52, 0.15, 0.06),
    ];

    private readonly VisualCollection _visuals;
    private double _time = 3;
    private double _sinceMove;

    public AmbientLight()
    {
        _visuals = new VisualCollection(this);
        foreach (var _ in Lights)
        {
            _visuals.Add(new DrawingVisual());
        }

        IsHitTestVisible = false;
        ClipToBounds = true;
        SizeChanged += (_, _) => Draw();
    }

    public Color Color { get => (Color)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }

    /// <summary>0 is off, 1 is normal.</summary>
    public double Strength { get => (double)GetValue(StrengthProperty); set => SetValue(StrengthProperty, value); }

    protected override int VisualChildrenCount => _visuals.Count;

    protected override Visual GetVisualChild(int index) => _visuals[index];

    // Five pixels a second need no more, and every step makes Windows draw the sidebar again.
    protected override double Interval => 0.1;

    protected override void Advance(double seconds)
    {
        _time += seconds;
        _sinceMove += seconds;
        if (_sinceMove >= 0.09)
        {
            _sinceMove = 0;
            Place();
        }
    }

    private void Draw()
    {
        for (var i = 0; i < Lights.Length; i++)
        {
            using var context = ((DrawingVisual)_visuals[i]).RenderOpen();
            if (Strength > 0 && ActualWidth > 0)
            {
                var radius = ActualWidth * Lights[i].Size;
                context.DrawEllipse(Glow(Color, Math.Min(0.6, Lights[i].Alpha * Strength)), null, new Point(), radius, radius * 0.8);
            }
        }

        Place();
    }

    private void Place()
    {
        for (var i = 0; i < Lights.Length; i++)
        {
            var light = Lights[i];
            var angle = (_time * light.Speed * Math.PI) + (i * 2.1);
            ((DrawingVisual)_visuals[i]).Offset = new Vector(
                (light.X + (Math.Sin(angle) * 0.07)) * ActualWidth,
                (light.Y + (Math.Cos(angle * 0.8) * 0.08)) * ActualHeight);
        }
    }
}
