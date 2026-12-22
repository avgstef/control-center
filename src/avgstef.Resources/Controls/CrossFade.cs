using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>Shows <see cref="Content"/> through <see cref="ContentTemplate"/>; new content melts in over the old while settling into place.</summary>
public sealed class CrossFade : Grid
{
    public static readonly DependencyProperty ContentProperty = DependencyProperty.Register(
        nameof(Content), typeof(object), typeof(CrossFade), new PropertyMetadata(null, (d, _) => ((CrossFade)d).Swap()));

    public static readonly DependencyProperty ContentTemplateProperty = DependencyProperty.Register(
        nameof(ContentTemplate), typeof(DataTemplate), typeof(CrossFade), new PropertyMetadata(null, (d, _) => ((CrossFade)d).Swap()));

    /// <summary>Where new content starts: 1.12 zooms out into place, 1 only fades.</summary>
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(CrossFade), new PropertyMetadata(1.12));

    /// <summary>How far to the side new content starts.</summary>
    public static readonly DependencyProperty SlideProperty = DependencyProperty.Register(
        nameof(Slide), typeof(double), typeof(CrossFade), new PropertyMetadata(0.0));

    public CrossFade() => ClipToBounds = false;

    public object? Content { get => GetValue(ContentProperty); set => SetValue(ContentProperty, value); }

    public DataTemplate? ContentTemplate { get => (DataTemplate?)GetValue(ContentTemplateProperty); set => SetValue(ContentTemplateProperty, value); }

    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

    public double Slide { get => (double)GetValue(SlideProperty); set => SetValue(SlideProperty, value); }

    private void Swap()
    {
        if (ContentTemplate is null)
        {
            return;
        }

        var old = Children.Cast<UIElement>().ToList();
        if (Content is null)
        {
            Children.Clear();
            return;
        }

        var next = new ContentPresenter { Content = Content, ContentTemplate = ContentTemplate };
        Children.Add(next);
        if (!MotionSettings.AnimationsEnabled || old.Count == 0)
        {
            old.ForEach(Children.Remove);
            return;
        }

        var scale = new ScaleTransform(Zoom, Zoom);
        var move = new TranslateTransform(-Slide, 0);
        next.RenderTransformOrigin = new Point(0.5, 0.5);
        next.RenderTransform = new TransformGroup { Children = { scale, move } };
        var time = MotionSettings.Scale(TimeSpan.FromMilliseconds(720));
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        var fade = new DoubleAnimation(0, 1, time) { EasingFunction = ease };
        fade.Completed += (_, _) => old.ForEach(Children.Remove);
        next.BeginAnimation(OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, time) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, time) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, time) { EasingFunction = ease });
        if (Slide != 0)
        {
            foreach (var element in old)
            {
                element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, MotionSettings.Scale(TimeSpan.FromMilliseconds(180))));
            }
        }
    }
}
