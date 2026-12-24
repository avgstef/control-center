using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>
/// The one way in which parts of a control appear and move: <c>ui:Reveal.On="{TemplateBinding IsMouseOver}"</c> fades an
/// element in and out, with <c>ui:Reveal.Slide="20"</c> it moves instead, and with <c>ui:Reveal.Turn="90"</c> it turns. It takes 120 ms, follows the speed chosen in
/// Settings, and changes at once when animations are off in avgstef or in Windows.
/// </summary>
public static class Reveal
{
    private static readonly TimeSpan Time = TimeSpan.FromMilliseconds(120);

    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Reveal), new PropertyMetadata(false, OnChanged));

    public static readonly DependencyProperty SlideProperty = DependencyProperty.RegisterAttached("Slide", typeof(double), typeof(Reveal), new PropertyMetadata(0.0));

    public static readonly DependencyProperty TurnProperty = DependencyProperty.RegisterAttached("Turn", typeof(double), typeof(Reveal), new PropertyMetadata(0.0));

    public static bool GetOn(DependencyObject element) => (bool)element.GetValue(OnProperty);

    public static void SetOn(DependencyObject element, bool value) => element.SetValue(OnProperty, value);

    public static double GetSlide(DependencyObject element) => (double)element.GetValue(SlideProperty);

    public static void SetSlide(DependencyObject element, double value) => element.SetValue(SlideProperty, value);

    public static double GetTurn(DependencyObject element) => (double)element.GetValue(TurnProperty);

    public static void SetTurn(DependencyObject element, double value) => element.SetValue(TurnProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        var on = (bool)e.NewValue;
        if (GetSlide(element) is var distance && distance != 0)
        {
            if (element.RenderTransform is not TranslateTransform { IsFrozen: false } move)
            {
                element.RenderTransform = move = new TranslateTransform();
            }

            Go(element, move, TranslateTransform.XProperty, on ? distance : 0);
        }
        else if (GetTurn(element) is var angle && angle != 0)
        {
            if (element.RenderTransform is not RotateTransform { IsFrozen: false } turn)
            {
                element.RenderTransform = turn = new RotateTransform();
            }

            Go(element, turn, RotateTransform.AngleProperty, on ? angle : 0);
        }
        else
        {
            Go(element, element, UIElement.OpacityProperty, on ? 1 : 0);
        }
    }

    private static void Go(FrameworkElement element, IAnimatable target, DependencyProperty property, double to)
    {
        // Before it was drawn there is nothing to move from: a switch that is on simply stands there.
        var time = MotionSettings.AnimationsEnabled && element.IsLoaded ? MotionSettings.Scale(Time) : TimeSpan.Zero;
        target.BeginAnimation(property, new DoubleAnimation(to, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}
