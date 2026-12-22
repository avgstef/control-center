using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using avgstef.App.Hud;

namespace avgstef.App.Views;

public partial class LaunchOverlay : UserControl
{
    private LaunchShow? _show;

    public LaunchOverlay()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
    }

    private void Attach()
    {
        if (_show is not null)
        {
            _show.PropertyChanged -= OnShowChanged;
        }

        _show = DataContext as LaunchShow;
        if (_show is not null)
        {
            _show.PropertyChanged += OnShowChanged;
        }
    }

    private void OnShowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LaunchShow.IsOpen))
        {
            if (_show!.IsOpen)
            {
                Open();
            }
            else
            {
                Root.Visibility = Visibility.Collapsed;
            }
        }
        else if (e.PropertyName == nameof(LaunchShow.IsLeaving) && _show!.IsLeaving)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            Run(Size, ScaleTransform.ScaleXProperty, 1, 1.35, 480, 0, ease);
            Run(Size, ScaleTransform.ScaleYProperty, 1, 1.35, 480, 0, ease);
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(440)));
        }
    }

    private void Open()
    {
        Root.Visibility = Visibility.Visible;
        Root.BeginAnimation(OpacityProperty, null);
        Size.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        Size.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        // The scene opens like an iris from the Play button.
        var out4 = new QuarticEase { EasingMode = EasingMode.EaseOut };
        var reach = Math.Sqrt((ActualWidth * ActualWidth) + (ActualHeight * ActualHeight));
        Iris.Center = new Point(ActualWidth * 0.3, ActualHeight * 0.45);
        Iris.BeginAnimation(EllipseGeometry.RadiusXProperty, new DoubleAnimation(0, reach, TimeSpan.FromMilliseconds(760)) { EasingFunction = out4 });
        Iris.BeginAnimation(EllipseGeometry.RadiusYProperty, new DoubleAnimation(0, reach, TimeSpan.FromMilliseconds(760)) { EasingFunction = out4 });

        // The outline draws itself; the dash is as long as the whole outline, measured in stroke widths.
        Hex.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(80, 0, TimeSpan.FromMilliseconds(1500)) { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
        Run(GemSize, ScaleTransform.ScaleXProperty, 0, 1, 900, 420, spring);
        Run(GemSize, ScaleTransform.ScaleYProperty, 0, 1, 900, 420, spring);
        Run(GemTurn, RotateTransform.AngleProperty, -270, 0, 1100, 420, out4);
        Run(TitleShift, TranslateTransform.YProperty, 46, 0, 720, 300, out4);
        Title.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(560)) { BeginTime = TimeSpan.FromMilliseconds(300) });
    }

    private static void Run(Animatable target, DependencyProperty property, double from, double to, int milliseconds, int delay, IEasingFunction ease)
    {
        target.SetValue(property, from);
        target.BeginAnimation(property, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { BeginTime = TimeSpan.FromMilliseconds(delay), EasingFunction = ease });
    }
}
