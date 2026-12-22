using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>
/// Small movements for any element, switched on in XAML: <c>ui:Motion.Enter="80"</c> lets it rise into place after 80 ms,
/// <c>ui:Motion.Lift="1.04"</c> lets it grow under the mouse and <c>ui:Motion.Press="True"</c> gives way while pressed.
/// Nothing moves when animations are turned off in Settings.
/// </summary>
public static class Motion
{
    private const double Rise = 18;

    public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached("Enter", typeof(double), typeof(Motion), new PropertyMetadata(double.NaN, OnEnterChanged));

    public static readonly DependencyProperty StaggerProperty = DependencyProperty.RegisterAttached("Stagger", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnStaggerChanged));

    public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached("Lift", typeof(double), typeof(Motion), new PropertyMetadata(1.0, OnLiftChanged));

    public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached("Press", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPressChanged));

    public static double GetEnter(DependencyObject element) => (double)element.GetValue(EnterProperty);

    public static void SetEnter(DependencyObject element, double value) => element.SetValue(EnterProperty, value);

    public static double GetStagger(DependencyObject element) => (double)element.GetValue(StaggerProperty);

    public static void SetStagger(DependencyObject element, double value) => element.SetValue(StaggerProperty, value);

    public static double GetLift(DependencyObject element) => (double)element.GetValue(LiftProperty);

    public static void SetLift(DependencyObject element, double value) => element.SetValue(LiftProperty, value);

    public static bool GetPress(DependencyObject element) => (bool)element.GetValue(PressProperty);

    public static void SetPress(DependencyObject element, bool value) => element.SetValue(PressProperty, value);

    /// <summary>Fades the element in while it rises into its place.</summary>
    public static void Play(FrameworkElement element, double delay, double rise = Rise)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var start = TimeSpan.FromMilliseconds(Math.Max(0, delay) * MotionSettings.SpeedFactor);
        var end = start + TimeSpan.FromMilliseconds(420 * MotionSettings.SpeedFactor);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var opacity = (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);
        element.BeginAnimation(UIElement.OpacityProperty, Path(0, opacity, start, end, ease));
        Parts(element).Move.BeginAnimation(TranslateTransform.YProperty, Path(rise, 0, start, end, ease));
    }

    /// <summary>Lets the children of a panel appear one after the other.</summary>
    public static void PlayChildren(Panel panel, double step, double delay = 0)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var i = 0;
        foreach (var child in panel.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible))
        {
            Play(child, delay + (Math.Min(i++, 12) * step));
        }
    }

    private static DoubleAnimationUsingKeyFrames Path(double from, double to, TimeSpan start, TimeSpan end, IEasingFunction ease)
    {
        var path = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
        path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, start));
        path.KeyFrames.Add(new EasingDoubleKeyFrame(to, end, ease));
        return path;
    }

    private static (ScaleTransform Size, TranslateTransform Move) Parts(FrameworkElement element)
    {
        if (element.RenderTransform is TransformGroup { IsFrozen: false } group && group.Children is [ScaleTransform size, TranslateTransform move])
        {
            return (size, move);
        }

        (size, move) = (new ScaleTransform(1, 1), new TranslateTransform());
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { size, move } };
        return (size, move);
    }

    private static void Grow(FrameworkElement element, double to, double milliseconds)
    {
        var size = Parts(element).Size;
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var change = new DoubleAnimation(to, MotionSettings.Scale(TimeSpan.FromMilliseconds(milliseconds))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, change);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, change);
    }

    private static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.Loaded -= OnEnterLoaded;
            if (!double.IsNaN((double)e.NewValue))
            {
                element.Loaded += OnEnterLoaded;
            }
        }
    }

    private static void OnEnterLoaded(object sender, RoutedEventArgs e) => Play((FrameworkElement)sender, GetEnter((DependencyObject)sender));

    private static void OnStaggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Panel panel)
        {
            panel.Loaded -= OnStaggerLoaded;
            panel.Loaded += OnStaggerLoaded;
        }
    }

    private static void OnStaggerLoaded(object sender, RoutedEventArgs e) => PlayChildren((Panel)sender, GetStagger((DependencyObject)sender), 90);

    private static void OnLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.MouseEnter -= OnLiftEnter;
            element.MouseLeave -= OnLiftLeave;
            element.MouseEnter += OnLiftEnter;
            element.MouseLeave += OnLiftLeave;
        }
    }

    private static void OnLiftEnter(object sender, MouseEventArgs e) => Grow((FrameworkElement)sender, GetLift((DependencyObject)sender), 200);

    private static void OnLiftLeave(object sender, MouseEventArgs e) => Grow((FrameworkElement)sender, 1, 260);

    private static void OnPressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.PreviewMouseLeftButtonDown += (_, _) => Grow(element, 0.965, 90);
            element.PreviewMouseLeftButtonUp += (_, _) => Grow(element, element.IsMouseOver ? GetLift(element) : 1, 220);
            element.MouseLeave += (_, _) => Grow(element, 1, 220);
        }
    }
}
