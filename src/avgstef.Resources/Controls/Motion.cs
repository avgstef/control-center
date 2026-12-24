using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>
/// Small movements for any element, switched on in XAML. Each one says something: where a part comes from, that it is new,
/// that it can be pressed, that its value changed.
/// <list type="bullet">
/// <item><c>Enter="80"</c>: rises into place after 80 ms when it is loaded; <c>Rise</c> says from how far below.</item>
/// <item><c>Stagger="40"</c>: the parts of a panel appear one after the other.</item>
/// <item><c>Row="True"</c>: a row of a list appears after the ones above it.</item>
/// <item><c>Appear="8"</c>: slides in when something on an open page becomes visible.</item>
/// <item><c>Pop="0.6"</c>: grows to its size when it becomes visible.</item>
/// <item><c>Beat="{Binding State}"</c>: beats once when the value changes.</item>
/// <item><c>Swing="{Binding Count}"</c>: swings like a bell when the number grows.</item>
/// <item><c>Lift="1.04"</c> and <c>Press="True"</c>: grows under the mouse and gives way while pressed.</item>
/// </list>
/// Nothing moves when animations are turned off in Settings or in Windows.
/// </summary>
public static class Motion
{
    private const double DefaultRise = 18;
    private const int MostSteps = 12;

    public static readonly DependencyProperty EnterProperty = Register("Enter", double.NaN, OnEnterChanged);

    public static readonly DependencyProperty RiseProperty = Register("Rise", DefaultRise, null);

    public static readonly DependencyProperty StaggerProperty = Register("Stagger", 0.0, OnStaggerChanged);

    public static readonly DependencyProperty RowProperty = Register("Row", false, OnRowChanged);

    public static readonly DependencyProperty AppearProperty = Register("Appear", double.NaN, OnAppearChanged);

    public static readonly DependencyProperty PopProperty = Register("Pop", double.NaN, OnPopChanged);

    public static readonly DependencyProperty BeatProperty = DependencyProperty.RegisterAttached("Beat", typeof(object), typeof(Motion), new PropertyMetadata(null, OnBeatChanged));

    public static readonly DependencyProperty SwingProperty = Register("Swing", 0, OnSwingChanged);

    public static readonly DependencyProperty LiftProperty = Register("Lift", 1.0, OnLiftChanged);

    public static readonly DependencyProperty PressProperty = Register("Press", false, OnPressChanged);

    public static double GetEnter(DependencyObject element) => (double)element.GetValue(EnterProperty);

    public static void SetEnter(DependencyObject element, double value) => element.SetValue(EnterProperty, value);

    public static double GetRise(DependencyObject element) => (double)element.GetValue(RiseProperty);

    public static void SetRise(DependencyObject element, double value) => element.SetValue(RiseProperty, value);

    public static double GetStagger(DependencyObject element) => (double)element.GetValue(StaggerProperty);

    public static void SetStagger(DependencyObject element, double value) => element.SetValue(StaggerProperty, value);

    public static bool GetRow(DependencyObject element) => (bool)element.GetValue(RowProperty);

    public static void SetRow(DependencyObject element, bool value) => element.SetValue(RowProperty, value);

    public static double GetAppear(DependencyObject element) => (double)element.GetValue(AppearProperty);

    public static void SetAppear(DependencyObject element, double value) => element.SetValue(AppearProperty, value);

    public static double GetPop(DependencyObject element) => (double)element.GetValue(PopProperty);

    public static void SetPop(DependencyObject element, double value) => element.SetValue(PopProperty, value);

    public static object? GetBeat(DependencyObject element) => element.GetValue(BeatProperty);

    public static void SetBeat(DependencyObject element, object? value) => element.SetValue(BeatProperty, value);

    public static int GetSwing(DependencyObject element) => (int)element.GetValue(SwingProperty);

    public static void SetSwing(DependencyObject element, int value) => element.SetValue(SwingProperty, value);

    public static double GetLift(DependencyObject element) => (double)element.GetValue(LiftProperty);

    public static void SetLift(DependencyObject element, double value) => element.SetValue(LiftProperty, value);

    public static bool GetPress(DependencyObject element) => (bool)element.GetValue(PressProperty);

    public static void SetPress(DependencyObject element, bool value) => element.SetValue(PressProperty, value);

    /// <summary>Fades the element in while it moves into its place, from below or from <paramref name="from"/>.</summary>
    public static void Play(FrameworkElement element, double delay, Vector? from = null, double milliseconds = 420)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var start = TimeSpan.FromMilliseconds(Math.Max(0, delay) * MotionSettings.SpeedFactor);
        var end = start + TimeSpan.FromMilliseconds(milliseconds * MotionSettings.SpeedFactor);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var opacity = (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);
        var way = from ?? new Vector(0, DefaultRise);
        // It can be seen early, so that the way it comes from is seen as well.
        element.BeginAnimation(UIElement.OpacityProperty, Path(0, opacity, start, start + ((end - start) * 0.55), ease));
        var move = Parts(element).Move;
        move.BeginAnimation(TranslateTransform.XProperty, way.X == 0 ? null : Path(way.X, 0, start, end, ease));
        move.BeginAnimation(TranslateTransform.YProperty, way.Y == 0 ? null : Path(way.Y, 0, start, end, ease));
    }

    /// <summary>Lets the children of a panel appear one after the other.</summary>
    public static void PlayChildren(Panel panel, double step, double delay = 0, Vector? from = null)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var i = 0;
        foreach (var child in panel.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible))
        {
            Play(child, delay + (Math.Min(i++, MostSteps) * step), from);
        }
    }

    /// <summary>The element was moved by the layout: it starts where it was, <paramref name="distance"/> away, and glides to its new place.</summary>
    public static void Follow(FrameworkElement element, double distance)
    {
        ArgumentNullException.ThrowIfNull(element);
        var move = Parts(element).Move;
        // It may still be on its way from the last change.
        var from = distance + move.Y;
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, MotionSettings.Scale(TimeSpan.FromMilliseconds(280)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        });
    }

    private static DependencyProperty Register<T>(string name, T start, PropertyChangedCallback? changed)
        => DependencyProperty.RegisterAttached(name, typeof(T), typeof(Motion), new PropertyMetadata(start, changed));

    private static DoubleAnimationUsingKeyFrames Path(double from, double to, TimeSpan start, TimeSpan end, IEasingFunction ease)
    {
        var path = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
        path.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, start));
        path.KeyFrames.Add(new EasingDoubleKeyFrame(to, end, ease));
        return path;
    }

    private static (ScaleTransform Size, TranslateTransform Move) Parts(FrameworkElement element)
    {
        if (element.RenderTransform is TransformGroup { IsFrozen: false } group && group.Children is [ScaleTransform size, TranslateTransform move])
        {
            return (size, move);
        }

        (size, move) = (new ScaleTransform(1, 1), new TranslateTransform());
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { size, move } };
        return (size, move);
    }

    private static void Grow(FrameworkElement element, double to, double milliseconds)
    {
        var size = Parts(element).Size;
        if (!MotionSettings.AnimationsEnabled)
        {
            return;
        }

        var change = new DoubleAnimation(to, MotionSettings.Scale(TimeSpan.FromMilliseconds(milliseconds))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, change);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, change);
    }

    /// <summary>From another size to its own, a touch too far and back.</summary>
    private static void Spring(FrameworkElement element, double from, double milliseconds)
    {
        if (!MotionSettings.CanMove)
        {
            return;
        }

        var size = Parts(element).Size;
        var change = new DoubleAnimation(from, 1, MotionSettings.Scale(TimeSpan.FromMilliseconds(milliseconds)))
        {
            EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, change);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, change);
    }

    private static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.Loaded -= OnEnterLoaded;
            if (!double.IsNaN((double)e.NewValue))
            {
                element.Loaded += OnEnterLoaded;
            }
        }
    }

    private static void OnEnterLoaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        Play(element, GetEnter(element), new Vector(0, GetRise(element)), Math.Abs(GetRise(element)) < DefaultRise ? 200 : 420);
    }

    private static void OnStaggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Panel panel)
        {
            panel.Loaded -= OnStaggerLoaded;
            panel.Loaded += OnStaggerLoaded;
        }
    }

    private static void OnStaggerLoaded(object sender, RoutedEventArgs e) => PlayChildren((Panel)sender, GetStagger((DependencyObject)sender), 90);

    private static void OnRowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.Loaded -= OnRowLoaded;
            if ((bool)e.NewValue)
            {
                element.Loaded += OnRowLoaded;
            }
        }
    }

    private static void OnRowLoaded(object sender, RoutedEventArgs e)
    {
        var row = (FrameworkElement)sender;
        var number = row.TemplatedParent is ContentPresenter holder && ItemsControl.ItemsControlFromItemContainer(holder) is { } list
            ? Math.Max(0, list.ItemContainerGenerator.IndexFromContainer(holder))
            : 0;
        Play(row, Math.Min(number, MostSteps) * 35, new Vector(0, 10), 320);
    }

    private static void OnAppearChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.IsVisibleChanged -= OnAppearing;
            if (!double.IsNaN((double)e.NewValue))
            {
                element.IsVisibleChanged += OnAppearing;
            }
        }
    }

    // While a page opens its parts are not loaded yet, and the page itself moves.
    private static void OnAppearing(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is FrameworkElement { IsLoaded: true } element && MotionSettings.CanMove)
        {
            Play(element, 0, new Vector(0, GetAppear(element)), 240);
        }
    }

    private static void OnPopChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.IsVisibleChanged -= OnPopping;
            if (!double.IsNaN((double)e.NewValue))
            {
                element.IsVisibleChanged += OnPopping;
            }
        }
    }

    private static void OnPopping(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Rows of a long list are used again while it scrolls. Their check marks must not jump at the reader.
        if (e.NewValue is true && sender is FrameworkElement { IsLoaded: true } element && element.TemplatedParent is not CheckBox { IsMouseOver: false, IsKeyboardFocused: false })
        {
            Spring(element, GetPop(element), 220);
        }
    }

    private static void OnBeatChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement { IsLoaded: true, IsVisible: true } element && e.NewValue is not null)
        {
            Spring(element, 0.2, 320);
        }
    }

    private static void OnSwingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement { IsLoaded: true, IsVisible: true } element || (int)e.NewValue <= (int)e.OldValue || !MotionSettings.CanMove)
        {
            return;
        }

        if (element.RenderTransform is not RotateTransform { IsFrozen: false } turn)
        {
            element.RenderTransformOrigin = new Point(0.5, 0.08);
            element.RenderTransform = turn = new RotateTransform();
        }

        var swing = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop, Duration = MotionSettings.Scale(TimeSpan.FromMilliseconds(900)) };
        foreach (var (angle, at) in new[] { (0.0, 0.0), (16, 0.14), (-13, 0.32), (9, 0.5), (-5, 0.68), (2, 0.84), (0, 1) })
        {
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(angle, KeyTime.FromPercent(at), new SineEase { EasingMode = EasingMode.EaseInOut }));
        }

        turn.BeginAnimation(RotateTransform.AngleProperty, swing);
    }

    private static void OnLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.MouseEnter -= OnLiftEnter;
            element.MouseLeave -= OnLiftLeave;
            element.MouseEnter += OnLiftEnter;
            element.MouseLeave += OnLiftLeave;
        }
    }

    private static void OnLiftEnter(object sender, MouseEventArgs e) => Grow((FrameworkElement)sender, GetLift((DependencyObject)sender), 200);

    private static void OnLiftLeave(object sender, MouseEventArgs e) => Grow((FrameworkElement)sender, 1, 260);

    private static void OnPressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element)
        {
            element.PreviewMouseLeftButtonDown += (_, _) => Grow(element, 0.965, 90);
            element.PreviewMouseLeftButtonUp += (_, _) => Grow(element, element.IsMouseOver ? GetLift(element) : 1, 220);
            element.MouseLeave += (_, _) => Grow(element, 1, 220);
        }
    }
}
