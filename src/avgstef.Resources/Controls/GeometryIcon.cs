using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>
/// Renders an avgstef icon (a 24x24 outline geometry) at any size with a constant stroke weight.
/// The stroke follows the inherited text foreground, so icons react to hover and selection like text does.
/// </summary>
public sealed class GeometryIcon : FrameworkElement
{
    private const double GridSize = 24;
    private const double DefaultSize = 18;

    static GeometryIcon()
    {
        // Icons keep their own size and sit centred instead of stretching to fill their container.
        HorizontalAlignmentProperty.OverrideMetadata(typeof(GeometryIcon), new FrameworkPropertyMetadata(HorizontalAlignment.Center));
        VerticalAlignmentProperty.OverrideMetadata(typeof(GeometryIcon), new FrameworkPropertyMetadata(VerticalAlignment.Center));
    }

    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(GeometryIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IconKeyProperty = DependencyProperty.Register(
        nameof(IconKey), typeof(string), typeof(GeometryIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(GeometryIcon),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(GeometryIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(GeometryIcon),
        new FrameworkPropertyMetadata(1.6, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The geometry to draw. Takes precedence over <see cref="IconKey"/>.</summary>
    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>Resource key of a geometry, e.g. "Icon.Cpu".</summary>
    public string? IconKey
    {
        get => (string?)GetValue(IconKeyProperty);
        set => SetValue(IconKeyProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>Stroke thickness in device-independent pixels at the rendered size.</summary>
    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
        => new(Math.Min(DefaultSize, availableSize.Width), Math.Min(DefaultSize, availableSize.Height));

    protected override void OnRender(DrawingContext drawingContext)
    {
        var geometry = Data ?? (string.IsNullOrEmpty(IconKey) ? null : TryFindResource(IconKey) as Geometry);
        var size = Math.Min(ActualWidth, ActualHeight);
        if (geometry is null || size <= 0)
        {
            return;
        }

        var scale = size / GridSize;
        var offsetX = (ActualWidth - size) / 2;
        var offsetY = (ActualHeight - size) / 2;

        var pen = new Pen(Foreground ?? Brushes.White, StrokeThickness / scale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();

        drawingContext.PushTransform(new TranslateTransform(offsetX, offsetY));
        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        drawingContext.DrawGeometry(Fill, pen, geometry);
        drawingContext.Pop();
        drawingContext.Pop();
    }
}
