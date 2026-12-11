using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>Slow continuous rotation for decorative rings. Low frame rate, stops when unloaded or when animations are off.</summary>
public static class Spin
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(Spin), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.Loaded -= OnLoaded;
        element.Unloaded -= OnUnloaded;
        if (e.NewValue is true)
        {
            element.Loaded += OnLoaded;
            element.Unloaded += OnUnloaded;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var rotate = new RotateTransform();
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = rotate;
        var animation = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(16 * MotionSettings.SpeedFactor)))
        {
            RepeatBehavior = RepeatBehavior.Forever,
        };
        Timeline.SetDesiredFrameRate(animation, 20);
        rotate.BeginAnimation(RotateTransform.AngleProperty, animation);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).RenderTransform is RotateTransform rotate)
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }
}
