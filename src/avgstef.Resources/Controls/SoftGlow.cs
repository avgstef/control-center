using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace avgstef.Resources.Controls;

/// <summary>
/// Soft light in the shape of a rectangle, for example around the main button. The light is calculated once as a small
/// picture and stretched. It needs no blur effect, so it costs nothing while something above it moves.
/// </summary>
public sealed class SoftGlow : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(SoftGlow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(SoftGlow), new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private (int Width, int Height, double Radius, Color Color) _drawn;
    private BitmapSource? _picture;

    public SoftGlow() => IsHitTestVisible = false;

    /// <summary>The colour of the light; only plain colours are used.</summary>
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    /// <summary>How far the light reaches over the edge.</summary>
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Fill is not SolidColorBrush { Color: var color } || Radius < 1 || ActualWidth < 1 || ActualHeight < 1)
        {
            return;
        }

        // One point of the picture for every seventh of the radius is enough for something this soft.
        var step = Math.Max(1, Radius / 7);
        var width = Math.Clamp((int)Math.Ceiling((ActualWidth + (Radius * 2)) / step), 4, 512);
        var height = Math.Clamp((int)Math.Ceiling((ActualHeight + (Radius * 2)) / step), 4, 512);
        if (_picture is null || _drawn != (width, height, Radius, color))
        {
            _picture = Paint(width, height, Radius, color);
            _drawn = (width, height, Radius, color);
        }

        drawingContext.DrawImage(_picture, new Rect(-Radius, -Radius, ActualWidth + (Radius * 2), ActualHeight + (Radius * 2)));
    }

    private BitmapSource Paint(int width, int height, double radius, Color color)
    {
        var across = Edge(width, ActualWidth, radius);
        var down = Edge(height, ActualHeight, radius);
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var alpha = across[x] * down[y];
                var i = ((y * width) + x) * 4;
                pixels[i] = (byte)((color.B * alpha) + 0.5);
                pixels[i + 1] = (byte)((color.G * alpha) + 0.5);
                pixels[i + 2] = (byte)((color.R * alpha) + 0.5);
                pixels[i + 3] = (byte)((255 * alpha) + 0.5);
            }
        }

        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        picture.Freeze();
        return picture;
    }

    /// <summary>Brightness along one side: nothing at the outside, half at the edge of the element, full one radius further in.</summary>
    private static double[] Edge(int points, double length, double radius)
    {
        var values = new double[points];
        for (var i = 0; i < points; i++)
        {
            var place = (i / (points - 1.0) * (length + (radius * 2))) - radius;
            values[i] = Math.Max(0, Ramp(place / radius) + Ramp((length - place) / radius) - 1);
        }

        return values;
    }

    private static double Ramp(double distance)
    {
        var t = Math.Clamp((distance + 1) / 2, 0, 1);
        return t * t * t * ((t * ((t * 6) - 15)) + 10);
    }
}
