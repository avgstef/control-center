using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>
/// Smooth, inertial mouse-wheel scrolling for any ScrollViewer. Each wheel notch moves a target offset, and the view
/// glides towards it on every rendered frame (CompositionTarget.Rendering), so it runs at the display's refresh rate:
/// 144, 240 Hz or more. Motion is time-based, so it feels the same at any frame rate. Nested scroll areas scroll first
/// and hand over to the outer one at their ends. Turned off with the app's animation setting.
/// </summary>
public static class SmoothScroll
{
    private const double PixelsPerLine = 40;

    /// <summary>0 = off, 1 = short, 2 = smooth, 3 = long.</summary>
    public static int Glide { get; set; } = 2;

    /// <summary>Higher = shorter glide.</summary>
    private static double BaseSpeed => Glide switch { 1 => 18, 3 => 5.5, _ => 9.5 };

    private static readonly ConditionalWeakTable<ScrollViewer, Animator> Animators = new();

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SmoothScroll), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    /// <summary>For content that was exchanged: the new content starts at its beginning, without gliding there.</summary>
    public static void JumpToTop(ScrollViewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (Animators.TryGetValue(viewer, out var animator))
        {
            animator.Stop();
        }

        viewer.ScrollToTop();
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer)
        {
            return;
        }

        viewer.PreviewMouseWheel -= OnPreviewMouseWheel;
        viewer.Unloaded -= OnUnloaded;
        if (e.NewValue is true)
        {
            viewer.PreviewMouseWheel += OnPreviewMouseWheel;
            viewer.Unloaded += OnUnloaded;
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (Animators.TryGetValue((ScrollViewer)sender, out var animator))
        {
            animator.Stop();
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        if (e.Handled || Glide == 0 || !MotionSettings.AnimationsEnabled || Keyboard.Modifiers != ModifierKeys.None || !UsesPixelOffsets(viewer))
        {
            return;
        }

        // The wheel event tunnels from the outermost scroll area inwards: let an inner area that can still move take it.
        var down = e.Delta < 0;
        if (InnerViewerCanScroll(viewer, e.OriginalSource as DependencyObject, down))
        {
            return;
        }

        var animator = Animators.GetValue(viewer, v => new Animator(v));
        if (!animator.CanMove(down))
        {
            return;
        }

        e.Handled = true;
        var lines = Math.Max(1, SystemParameters.WheelScrollLines);
        animator.AddDelta(-e.Delta / 120.0 * lines * PixelsPerLine);
    }

    /// <summary>Item-based virtualizing lists scroll in whole items; only pixel-based offsets can glide.</summary>
    private static bool UsesPixelOffsets(ScrollViewer viewer)
    {
        if (!viewer.CanContentScroll)
        {
            return true;
        }

        return viewer.TemplatedParent is ItemsControl items && VirtualizingPanel.GetScrollUnit(items) == ScrollUnit.Pixel;
    }

    private static bool InnerViewerCanScroll(ScrollViewer outer, DependencyObject? source, bool down)
    {
        for (var node = source; node is not null && !ReferenceEquals(node, outer); node = Parent(node))
        {
            if (node is ScrollViewer inner && inner.ScrollableHeight > 0)
            {
                var offset = Animators.TryGetValue(inner, out var animator) && animator.IsRunning ? animator.Target : inner.VerticalOffset;
                if (down ? offset < inner.ScrollableHeight - 0.5 : offset > 0.5)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static DependencyObject? Parent(DependencyObject node)
        => node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node)
            : node is FrameworkContentElement content ? content.Parent : LogicalTreeHelper.GetParent(node);

    private sealed class Animator
    {
        private readonly WeakReference<ScrollViewer> _viewer;
        private TimeSpan _lastFrame;
        private double _current;
        private double _asked;

        public Animator(ScrollViewer viewer) => _viewer = new WeakReference<ScrollViewer>(viewer);

        public double Target { get; private set; }

        public bool IsRunning { get; private set; }

        public bool CanMove(bool down)
        {
            if (!_viewer.TryGetTarget(out var viewer) || viewer.ScrollableHeight <= 0)
            {
                return false;
            }

            var offset = IsRunning ? Target : viewer.VerticalOffset;
            return down ? offset < viewer.ScrollableHeight - 0.5 : offset > 0.5;
        }

        public void AddDelta(double pixels)
        {
            if (!_viewer.TryGetTarget(out var viewer))
            {
                return;
            }

            if (!IsRunning)
            {
                _current = _asked = viewer.VerticalOffset;
                Target = _current;
                _lastFrame = TimeSpan.Zero;
                IsRunning = true;
                CompositionTarget.Rendering += OnRendering;
            }

            Target = Math.Clamp(Target + pixels, 0, viewer.ScrollableHeight);
        }

        public void Stop()
        {
            if (IsRunning)
            {
                IsRunning = false;
                CompositionTarget.Rendering -= OnRendering;
            }
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            if (!_viewer.TryGetTarget(out var viewer) || !viewer.IsLoaded)
            {
                Stop();
                return;
            }

            var now = e is RenderingEventArgs rendering ? rendering.RenderingTime : TimeSpan.FromTicks(Environment.TickCount64 * TimeSpan.TicksPerMillisecond);
            if (now == _lastFrame)
            {
                return; // Rendering can fire more than once per frame.
            }

            var seconds = _lastFrame == TimeSpan.Zero ? 1.0 / 120 : Math.Clamp((now - _lastFrame).TotalSeconds, 0, 0.05);
            _lastFrame = now;

            // If the user dragged the scrollbar or content changed size, continue from where the view really is.
            if (Math.Abs(viewer.VerticalOffset - _asked) > 2)
            {
                _current = viewer.VerticalOffset;
            }

            Target = Math.Clamp(Target, 0, viewer.ScrollableHeight);
            var remaining = Target - _current;
            if (Math.Abs(remaining) < 0.5)
            {
                _current = Target;
                viewer.ScrollToVerticalOffset(Target);
                Stop();
                return;
            }

            // Exponential ease-out, independent of frame rate.
            var speed = BaseSpeed / Math.Max(0.3, MotionSettings.SpeedFactor);
            _current += remaining * (1 - Math.Exp(-speed * seconds));
            _asked = Math.Clamp(_current, 0, viewer.ScrollableHeight);
            viewer.ScrollToVerticalOffset(_current);
        }
    }
}
