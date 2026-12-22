using System.Windows;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>Cuts everything inside an element to rounded corners, including children that are larger than it.</summary>
public static class Rounded
{
    public static readonly DependencyProperty CornersProperty = DependencyProperty.RegisterAttached("Corners", typeof(double), typeof(Rounded), new PropertyMetadata(0.0, OnCornersChanged));

    public static double GetCorners(DependencyObject element) => (double)element.GetValue(CornersProperty);

    public static void SetCorners(DependencyObject element, double value) => element.SetValue(CornersProperty, value);

    private static void OnCornersChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.SizeChanged -= OnSizeChanged;
            element.SizeChanged += OnSizeChanged;
            Cut(element);
        }
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Cut((FrameworkElement)sender);

    private static void Cut(FrameworkElement element)
    {
        var radius = GetCorners(element);
        var shape = new RectangleGeometry(new Rect(element.RenderSize), radius, radius);
        shape.Freeze();
        element.Clip = shape;
    }
}
