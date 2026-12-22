using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using avgstef.Resources.Controls;

namespace avgstef.App.Views;

public partial class PlayView : UserControl
{
    public PlayView() => InitializeComponent();

    /// <summary>The picture leans a little away from the pointer, which gives it depth.</summary>
    private void OnHeroMouseMove(object sender, MouseEventArgs e)
    {
        var at = e.GetPosition(Hero);
        Lean(((at.X / Hero.ActualWidth) - 0.5) * -22, ((at.Y / Hero.ActualHeight) - 0.5) * -14);
    }

    private void OnHeroMouseLeave(object sender, MouseEventArgs e) => Lean(0, 0);

    private void Lean(double x, double y)
    {
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ArtShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
        ArtShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
    }
}
