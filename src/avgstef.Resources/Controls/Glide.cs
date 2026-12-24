using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>
/// Lets the thumb of a slider glide when its value is set by something else, such as another profile. The hand and the arrow
/// keys are followed at once. The template binds its track to <c>ui:Glide.Shown</c>.
/// </summary>
public static class Glide
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Glide), new PropertyMetadata(false, OnOnChanged));

    public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached("Shown", typeof(double), typeof(Glide), new PropertyMetadata(0.0));

    public static bool GetOn(DependencyObject element) => (bool)element.GetValue(OnProperty);

    public static void SetOn(DependencyObject element, bool value) => element.SetValue(OnProperty, value);

    public static double GetShown(DependencyObject element) => (double)element.GetValue(ShownProperty);

    public static void SetShown(DependencyObject element, double value) => element.SetValue(ShownProperty, value);

    private static void OnOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Slider slider)
        {
            slider.ValueChanged -= OnValueChanged;
            if ((bool)e.NewValue)
            {
                slider.ValueChanged += OnValueChanged;
                Stand(slider);
            }
        }
    }

    private static void OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        var slider = (Slider)sender;
        if (!slider.IsLoaded || !MotionSettings.CanMove || slider.IsMouseCaptureWithin || slider.IsKeyboardFocusWithin)
        {
            Stand(slider);
            return;
        }

        var start = GetShown(slider);
        SetShown(slider, slider.Value);
        slider.BeginAnimation(ShownProperty, new DoubleAnimation(start, slider.Value, MotionSettings.Scale(TimeSpan.FromMilliseconds(380))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    private static void Stand(Slider slider)
    {
        slider.BeginAnimation(ShownProperty, null);
        SetShown(slider, slider.Value);
    }
}
