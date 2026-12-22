using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace avgstef.Resources.Controls;

/// <summary>Global motion preference, set from user settings. Lets controls skip animations entirely.</summary>
public static class MotionSettings
{
    public static bool AnimationsEnabled { get; set; } = true;

    /// <summary>Multiplies animation durations: 1.4 relaxed, 1.0 normal, 0.65 snappy.</summary>
    public static double SpeedFactor { get; set; } = 1.0;

    public static Duration Scale(TimeSpan duration) => new(TimeSpan.FromMilliseconds(duration.TotalMilliseconds * SpeedFactor));
}

/// <summary>
/// A content host with a transition: new content fades in while its parts rise into place one after the other.
/// With <see cref="Step"/> 0 the content moves as one piece.
/// </summary>
public sealed class TransitionContentControl : ContentControl
{
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(double), typeof(TransitionContentControl), new PropertyMetadata(55.0));

    /// <summary>Milliseconds between two parts.</summary>
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (!MotionSettings.AnimationsEnabled || newContent is null)
        {
            BeginAnimation(OpacityProperty, null);
            return;
        }

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, MotionSettings.Scale(TimeSpan.FromMilliseconds(240))));
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!ReferenceEquals(Content, newContent))
            {
                return;
            }

            if (Step > 0 && FirstGroup(this, 0) is { } group)
            {
                Motion.PlayChildren(group, Step);
            }
            else if (VisualTreeHelper.GetChildrenCount(this) > 0 && VisualTreeHelper.GetChild(this, 0) is FrameworkElement whole)
            {
                Motion.Play(whole, 0);
            }
        });
    }

    /// <summary>The outermost panel with more than one part, which is the layout of the page.</summary>
    private static Panel? FirstGroup(DependencyObject parent, int depth)
    {
        for (var i = 0; depth < 16 && i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Panel panel && child.GetType().Assembly != typeof(TransitionContentControl).Assembly && !panel.IsItemsHost
                && (panel.TemplatedParent is null or ContentPresenter) && panel.Children.OfType<FrameworkElement>().Count(c => c.Visibility == Visibility.Visible) > 1)
            {
                return panel;
            }

            if (FirstGroup(child, depth + 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
