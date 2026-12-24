using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>
/// A number that runs to its value: <c>ui:CountUp.Text="{Binding FpsText}"</c> instead of <c>Text</c>. It starts at zero when
/// the page opens and afterwards at the last value. It always ends on the exact text that was given.
/// </summary>
public static class CountUp
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(CountUp), new PropertyMetadata(null, OnTextChanged));

    private static readonly DependencyProperty RunProperty = DependencyProperty.RegisterAttached("Run", typeof(Run), typeof(CountUp), new PropertyMetadata(null));

    private static readonly DependencyProperty AtProperty = DependencyProperty.RegisterAttached("At", typeof(double), typeof(CountUp), new PropertyMetadata(1.0, OnAtChanged));

    /// <summary>From where to where a text runs.</summary>
    private sealed record Run(RunningNumber To, double From, string Text)
    {
        public double Value(double at) => From + ((To.Value - From) * at);
    }

    public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string? value) => element.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block)
        {
            return;
        }

        var text = (string?)e.NewValue ?? string.Empty;
        // A screen reader reads the value and never a number on its way.
        AutomationProperties.SetName(block, text);
        if (!block.IsLoaded)
        {
            block.Loaded -= OnLoaded;
            block.Loaded += OnLoaded;
            Stand(block, text);
            return;
        }

        var before = (Run?)block.GetValue(RunProperty);
        var from = before?.Value((double)block.GetValue(AtProperty)) ?? RunningNumber.Read((string?)e.OldValue)?.Value;
        if (from is { } start && RunningNumber.Read(text) is { } to && to.IsLike(before?.To ?? RunningNumber.Read((string?)e.OldValue)))
        {
            Go(block, to, start, text, 260);
        }
        else
        {
            Stand(block, text);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var block = (TextBlock)sender;
        block.Loaded -= OnLoaded;
        if (GetText(block) is { } text && RunningNumber.Read(text) is { Value: > 0 } to)
        {
            Go(block, to, 0, text, 750);
        }
    }

    private static void Go(TextBlock block, RunningNumber to, double from, string text, double milliseconds)
    {
        if (!MotionSettings.CanMove || from.Equals(to.Value))
        {
            Stand(block, text);
            return;
        }

        block.BeginAnimation(AtProperty, null);
        block.SetValue(RunProperty, new Run(to, from, text));
        block.Text = to.At(from);
        block.BeginAnimation(AtProperty, new DoubleAnimation(0, 1, MotionSettings.Scale(TimeSpan.FromMilliseconds(milliseconds))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }

    private static void Stand(TextBlock block, string text)
    {
        block.ClearValue(RunProperty);
        block.BeginAnimation(AtProperty, null);
        block.Text = text;
    }

    private static void OnAtChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock block && block.GetValue(RunProperty) is Run run)
        {
            var at = (double)e.NewValue;
            block.Text = at >= 1 ? run.Text : run.To.At(run.Value(at));
        }
    }
}
