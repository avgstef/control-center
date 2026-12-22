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

/// <summary>A content host that fades new content in briefly, so a page change is noticed but never waited for.</summary>
public sealed class TransitionContentControl : ContentControl
{
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        BeginAnimation(OpacityProperty, MotionSettings.AnimationsEnabled && newContent is not null
            ? new DoubleAnimation(0.4, 1, MotionSettings.Scale(TimeSpan.FromMilliseconds(120)))
            : null);
    }
}
