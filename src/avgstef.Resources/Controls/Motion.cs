using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace avgstef.Resources.Controls;

/// <summary>
/// Attached motion behaviours used across the UI. All of them respect <see cref="MotionSettings.AnimationsEnabled"/>
/// and stop when their element unloads, so nothing animates off-screen.
/// <list type="bullet">
/// <item><c>Motion.Entrance</c> + <c>Motion.EntranceDelay</c>: fade, lift and scale in when the element appears (staggered lists).</item>
/// <item><c>Motion.HoverScale</c>: smoothly scales the element while the mouse is over it.</item>
/// <item><c>Motion.FlowDash</c>: moves a dashed stroke along a shape (data-flow lines), at a low frame rate.</item>
/// </list>
/// </summary>
public static class Motion
{
    private static readonly TimeSpan EntranceTime = TimeSpan.FromMilliseconds(420);
    private static readonly TimeSpan HoverTime = TimeSpan.FromMilliseconds(170);
    private static readonly IEasingFunction EaseOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction Spring = Freeze(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 });

    public static readonly DependencyProperty EntranceProperty = DependencyProperty.RegisterAttached(
        "Entrance", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnEntranceChanged));

    public static readonly DependencyProperty EntranceDelayProperty = DependencyProperty.RegisterAttached(
        "EntranceDelay", typeof(int), typeof(Motion), new PropertyMetadata(0));

    public static readonly DependencyProperty HoverScaleProperty = DependencyProperty.RegisterAttached(
        "HoverScale", typeof(double), typeof(Motion), new PropertyMetadata(1.0, OnHoverScaleChanged));

    public static readonly DependencyProperty FlowDashProperty = DependencyProperty.RegisterAttached(
        "FlowDash", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnFlowDashChanged));

    private static readonly DependencyProperty TransformsProperty = DependencyProperty.RegisterAttached(
        "Transforms", typeof(MotionTransforms), typeof(Motion), new PropertyMetadata(null));

    public static bool GetEntrance(DependencyObject element) => (bool)element.GetValue(EntranceProperty);

    public static void SetEntrance(DependencyObject element, bool value) => element.SetValue(EntranceProperty, value);

    public static int GetEntranceDelay(DependencyObject element) => (int)element.GetValue(EntranceDelayProperty);

    public static void SetEntranceDelay(DependencyObject element, int value) => element.SetValue(EntranceDelayProperty, value);

    public static double GetHoverScale(DependencyObject element) => (double)element.GetValue(HoverScaleProperty);

    public static void SetHoverScale(DependencyObject element, double value) => element.SetValue(HoverScaleProperty, value);

    public static bool GetFlowDash(DependencyObject element) => (bool)element.GetValue(FlowDashProperty);

    public static void SetFlowDash(DependencyObject element, bool value) => element.SetValue(FlowDashProperty, value);

    // ---------------------------------------------------------------- Entrance

    private static void OnEntranceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.Loaded -= OnEntranceLoaded;
        if (e.NewValue is true)
        {
            element.Loaded += OnEntranceLoaded;
        }
    }

    private static void OnEntranceLoaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var delay = TimeSpan.FromMilliseconds(Math.Max(0, GetEntranceDelay(element)) * MotionSettings.SpeedFactor);
        var transforms = GetTransforms(element);

        var fade = Hold(0, 1, delay, EaseOut);
        fade.Completed += (_, _) => element.BeginAnimation(UIElement.OpacityProperty, null);
        element.BeginAnimation(UIElement.OpacityProperty, fade);
        transforms.Translate.BeginAnimation(TranslateTransform.YProperty, Hold(18, 0, delay, EaseOut));
        transforms.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Hold(0.94, 1, delay, Spring));
        transforms.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Hold(0.94, 1, delay, Spring));
    }

    /// <summary>Keeps the start value during the delay (no flash of content), then animates to the end value.</summary>
    private static DoubleAnimationUsingKeyFrames Hold(double from, double to, TimeSpan delay, IEasingFunction ease)
    {
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(delay)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(delay + MotionSettings.Scale(EntranceTime).TimeSpan), ease));
        return animation;
    }

    // ---------------------------------------------------------------- Hover scale

    private static void OnHoverScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.MouseEnter -= OnHoverEnter;
        element.MouseLeave -= OnHoverLeave;
        if (e.NewValue is double scale && Math.Abs(scale - 1) > 0.001)
        {
            element.MouseEnter += OnHoverEnter;
            element.MouseLeave += OnHoverLeave;
        }
    }

    private static void OnHoverEnter(object sender, System.Windows.Input.MouseEventArgs e)
        => AnimateScale((FrameworkElement)sender, GetHoverScale((FrameworkElement)sender));

    private static void OnHoverLeave(object sender, System.Windows.Input.MouseEventArgs e)
        => AnimateScale((FrameworkElement)sender, 1);

    private static void AnimateScale(FrameworkElement element, double target)
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var scale = GetTransforms(element).Scale;
        var animation = new DoubleAnimation(target, MotionSettings.Scale(HoverTime)) { EasingFunction = target > 1 ? Spring : EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    // ---------------------------------------------------------------- Flowing dashes

    private static void OnFlowDashChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Shape shape)
        {
            return;
        }

        shape.Loaded -= OnFlowLoaded;
        shape.Unloaded -= OnFlowUnloaded;
        if (e.NewValue is true)
        {
            shape.Loaded += OnFlowLoaded;
            shape.Unloaded += OnFlowUnloaded;
        }
    }

    private static void OnFlowLoaded(object sender, RoutedEventArgs e)
    {
        var shape = (Shape)sender;
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var period = shape.StrokeDashArray?.Sum() ?? 4;
        if (period <= 0)
        {
            period = 4;
        }

        var animation = new DoubleAnimation(0, -period, MotionSettings.Scale(TimeSpan.FromSeconds(0.9)))
        {
            RepeatBehavior = RepeatBehavior.Forever,
        };

        // A dotted line does not need 60 fps; 24 keeps the motion smooth at a fraction of the cost.
        Timeline.SetDesiredFrameRate(animation, 24);
        shape.BeginAnimation(Shape.StrokeDashOffsetProperty, animation);
    }

    private static void OnFlowUnloaded(object sender, RoutedEventArgs e)
        => ((Shape)sender).BeginAnimation(Shape.StrokeDashOffsetProperty, null);

    // ---------------------------------------------------------------- Shared

    private static MotionTransforms GetTransforms(FrameworkElement element)
    {
        if (element.GetValue(TransformsProperty) is MotionTransforms existing)
        {
            return existing;
        }

        var transforms = new MotionTransforms();
        var group = new TransformGroup();
        group.Children.Add(transforms.Scale);
        group.Children.Add(transforms.Translate);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = group;
        element.SetValue(TransformsProperty, transforms);
        return transforms;
    }

    private static T Freeze<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private sealed class MotionTransforms
    {
        public ScaleTransform Scale { get; } = new();

        public TranslateTransform Translate { get; } = new();
    }
}
