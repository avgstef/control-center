using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>Global motion preference, set from user settings. Lets controls skip animations entirely.</summary>
public static class MotionSettings
{
    public static bool AnimationsEnabled { get; set; } = true;

    /// <summary>Multiplies animation durations: 1.4 relaxed, 1.0 normal, 0.65 snappy.</summary>
    public static double SpeedFactor { get; set; } = 1.0;

    public static Duration Scale(TimeSpan duration) => new(TimeSpan.FromMilliseconds(duration.TotalMilliseconds * SpeedFactor));
}

/// <summary>A content host that fades, lifts and gently scales new content in when it changes (page transitions).</summary>
public sealed class TransitionContentControl : ContentControl
{
    private static readonly TimeSpan TransitionTime = TimeSpan.FromMilliseconds(340);
    private const double Offset = 22;

    private readonly TranslateTransform _translate = new();
    private readonly ScaleTransform _scale = new();

    public TransitionContentControl()
    {
        var group = new TransformGroup();
        group.Children.Add(_scale);
        group.Children.Add(_translate);
        RenderTransform = group;
        RenderTransformOrigin = new Point(0.5, 0.35);
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);

        if (!MotionSettings.AnimationsEnabled || newContent is null)
        {
            BeginAnimation(OpacityProperty, null);
            _translate.BeginAnimation(TranslateTransform.YProperty, null);
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Opacity = 1;
            return;
        }

        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var duration = MotionSettings.Scale(TransitionTime);
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Offset, 0, duration) { EasingFunction = ease });
        var scale = new DoubleAnimation(0.985, 1, duration) { EasingFunction = ease };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
    }
}
