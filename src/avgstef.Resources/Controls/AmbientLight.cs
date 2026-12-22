using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>
/// The light in the room: two large soft glows that drift slowly and a small one that follows the pointer. Changing a
/// colour fades to it, so choosing another game changes the mood of the whole window.
/// </summary>
public sealed class AmbientLight : LiveElement
{
    // The glows cover the whole window, so they are redrawn 20 times a second instead of every frame.
    private const double Interval = 0.05;

    public static readonly DependencyProperty PrimaryProperty = DependencyProperty.Register(
        nameof(Primary), typeof(Color), typeof(AmbientLight), new PropertyMetadata(Color.FromRgb(0xFF, 0x7A, 0x1A), OnColorChanged));

    public static readonly DependencyProperty SecondaryProperty = DependencyProperty.Register(
        nameof(Secondary), typeof(Color), typeof(AmbientLight), new PropertyMetadata(Color.FromRgb(0x8A, 0x2F, 0x5C), OnColorChanged));

    public static readonly DependencyProperty StrengthProperty = DependencyProperty.Register(
        nameof(Strength), typeof(double), typeof(AmbientLight), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private Color _primary = Color.FromRgb(0xFF, 0x7A, 0x1A);
    private Color _secondary = Color.FromRgb(0x8A, 0x2F, 0x5C);
    private Point _pointer = new(700, 200);
    private Point _light = new(700, 200);
    private double _time;
    private double _wait;

    public AmbientLight()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public Color Primary { get => (Color)GetValue(PrimaryProperty); set => SetValue(PrimaryProperty, value); }

    public Color Secondary { get => (Color)GetValue(SecondaryProperty); set => SetValue(SecondaryProperty, value); }

    /// <summary>0 turns the light off; 1 is normal.</summary>
    public double Strength { get => (double)GetValue(StrengthProperty); set => SetValue(StrengthProperty, value); }

    /// <summary>Tells the light where the pointer is, in this element's coordinates.</summary>
    public void PointTo(Point position) => _pointer = position;

    protected override void Advance(double seconds)
    {
        _wait += seconds;
        if (_wait < Interval || Strength <= 0)
        {
            return;
        }

        var step = _wait;
        _wait = 0;
        _time += step;
        var ease = Math.Min(1, step * 3.2);
        _primary = Mix(_primary, Primary, ease);
        _secondary = Mix(_secondary, Secondary, ease);
        var follow = Math.Min(1, step * 6);
        _light = new Point(_light.X + ((_pointer.X - _light.X) * follow), _light.Y + ((_pointer.Y - _light.Y) * follow));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var (width, height, strength) = (ActualWidth, ActualHeight, Strength);
        if (width <= 0 || height <= 0 || strength <= 0)
        {
            return;
        }

        var driftX = Math.Sin(_time * 0.21) * width * 0.05;
        var driftY = Math.Cos(_time * 0.17) * height * 0.05;
        drawingContext.DrawEllipse(Glow(_primary, 0.30 * strength), null, new Point((width * 0.46) + driftX, (height * 0.02) + driftY), width * 0.5, height * 0.62);
        drawingContext.DrawEllipse(Glow(_secondary, 0.36 * strength), null, new Point((width * 0.98) - driftX, (height * 1.02) - driftY), width * 0.44, height * 0.6);
        drawingContext.DrawEllipse(Glow(_primary, 0.13 * strength), null, _light, 330, 330);
    }

    private static void OnColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var light = (AmbientLight)d;
        if (!MotionSettings.AnimationsEnabled || !light.IsLoaded)
        {
            light._primary = light.Primary;
            light._secondary = light.Secondary;
            light.InvalidateVisual();
        }
    }
}
