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

    /// <summary>False as well while the window is not in use or a game runs: then new values are simply there.</summary>
    public static bool CanMove => AnimationsEnabled && !Pulse.IsSuspended;

    public static Duration Scale(TimeSpan duration) => new(TimeSpan.FromMilliseconds(duration.TotalMilliseconds * SpeedFactor));
}

/// <summary>
/// A content host with a transition: new content fades in while its parts move into place one after the other. They come from
/// the side of the page that was opened: from the right for a tab further right, from below for a place further down.
/// With <see cref="Step"/> 0 the content moves as one piece.
/// </summary>
public sealed class TransitionContentControl : ContentControl
{
    private const double Sideways = 34;
    private const double Upwards = 18;

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(double), typeof(TransitionContentControl), new PropertyMetadata(55.0));

    public static readonly DependencyProperty SideProperty = DependencyProperty.Register(nameof(Side), typeof(int), typeof(TransitionContentControl), new PropertyMetadata(0));

    public static readonly DependencyProperty HeightSideProperty = DependencyProperty.Register(nameof(HeightSide), typeof(int), typeof(TransitionContentControl), new PropertyMetadata(1));

    public static readonly DependencyProperty StampProperty = DependencyProperty.Register(nameof(Stamp), typeof(int), typeof(TransitionContentControl), new PropertyMetadata(0, (d, _) => ((TransitionContentControl)d).Play()));

    private bool _isWaiting;

    /// <summary>Milliseconds between two parts.</summary>
    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    /// <summary>1 when the content comes from the right, -1 from the left, 0 from neither.</summary>
    public int Side { get => (int)GetValue(SideProperty); set => SetValue(SideProperty, value); }

    /// <summary>1 when the content comes from below, -1 from above, 0 from neither.</summary>
    public int HeightSide { get => (int)GetValue(HeightSideProperty); set => SetValue(HeightSideProperty, value); }

    /// <summary>A new number plays the transition again, for a page that shows another of its own parts.</summary>
    public int Stamp { get => (int)GetValue(StampProperty); set => SetValue(StampProperty, value); }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        Play();
    }

    private void Play()
    {
        if (!MotionSettings.AnimationsEnabled || Content is null)
        {
            BeginAnimation(OpacityProperty, null);
            return;
        }

        // Only hides the content until its parts start to move by themselves.
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, MotionSettings.Scale(TimeSpan.FromMilliseconds(70))));
        if (_isWaiting)
        {
            return;
        }

        _isWaiting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _isWaiting = false;
            var from = new Vector(Side * Sideways, HeightSide * Upwards);
            if (Step > 0 && FirstGroup(this, 0) is { } group)
            {
                // Sideways the parts belong together; only upwards they follow each other clearly.
                Motion.PlayChildren(group, Side == 0 ? Step : Step / 3, 0, from);
            }
            else if (VisualTreeHelper.GetChildrenCount(this) > 0 && VisualTreeHelper.GetChild(this, 0) is FrameworkElement whole)
            {
                Motion.Play(whole, 0, from);
            }
        });
    }

    /// <summary>The outermost panel with more than one part, which is the layout of the page.</summary>
    private static Panel? FirstGroup(DependencyObject parent, int depth)
    {
        for (var i = 0; depth < 16 && i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Panel panel && (child is FlowStack || child.GetType().Assembly != typeof(TransitionContentControl).Assembly) && !panel.IsItemsHost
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
