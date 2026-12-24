using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace avgstef.Resources.Controls;

/// <summary>
/// The line under the chosen tab. It lies over a row of tabs, inside the template of their list, and glides from one to the
/// next. A row of other tabs starts with its line in place.
/// </summary>
public sealed class SlidingMark : FrameworkElement
{
    private const double Thickness = 2;

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(SlidingMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty PlaceProperty = DependencyProperty.Register("Place", typeof(Rect), typeof(SlidingMark), new FrameworkPropertyMetadata(Rect.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    private ToggleButton? _chosen;
    private FrameworkElement? _row;
    private Rect _target = Rect.Empty;
    private int _glide;
    private bool _isGliding;

    public SlidingMark()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => Attach();
        SizeChanged += (_, _) => Move(false);
    }

    public Brush? Brush { get => (Brush?)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    /// <summary>Where the line ends up, in its own coordinates.</summary>
    public Rect Target => _target;

    private void Attach()
    {
        if (_row is not null || TemplatedParent is not FrameworkElement row)
        {
            return;
        }

        _row = row;
        row.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(OnChecked), true);
        row.LayoutUpdated += OnLayoutUpdated;
        _chosen = Find(row);
        Move(false);
    }

    private void OnChecked(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is ToggleButton chosen)
        {
            var glides = _chosen is { IsLoaded: true } && !ReferenceEquals(_chosen, chosen) && _row!.IsAncestorOf(_chosen);
            _chosen = chosen;
            // The layout answers before the line starts. It must not put the line there already.
            _isGliding = glides;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Move(glides));
        }
    }

    /// <summary>A bold name or another window width moves the tabs a little; the line follows without a movement of its own.</summary>
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (!_isGliding && Measure() is { IsEmpty: false } now && (_target.IsEmpty || !Same(now, _target)))
        {
            Move(false);
        }
    }

    private static bool Same(Rect a, Rect b) => Math.Abs(a.X - b.X) < 0.5 && Math.Abs(a.Y - b.Y) < 0.5 && Math.Abs(a.Width - b.Width) < 0.5;

    private Rect Measure()
    {
        if (_chosen is not { IsLoaded: true, IsVisible: true, ActualWidth: > 0 } || _row is null || !_row.IsAncestorOf(_chosen) || !_row.IsAncestorOf(this))
        {
            return Rect.Empty;
        }

        var corner = _chosen.TransformToVisual(this).Transform(new Point(0, _chosen.ActualHeight - Thickness));
        return new Rect(corner.X, corner.Y, _chosen.ActualWidth, Thickness);
    }

    private void Move(bool glides)
    {
        var target = Measure();
        var from = (Rect)GetValue(PlaceProperty);
        _target = target;
        _glide++;
        _isGliding = false;
        if (!glides || target.IsEmpty || from.IsEmpty || !MotionSettings.CanMove)
        {
            BeginAnimation(PlaceProperty, null);
            SetValue(PlaceProperty, target);
            return;
        }

        var glide = new RectAnimation(from, target, MotionSettings.Scale(TimeSpan.FromMilliseconds(260))) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop };
        var number = _glide;
        glide.Completed += (_, _) =>
        {
            // The names of the tabs may have moved while the line was on its way.
            if (number == _glide)
            {
                Move(false);
            }
        };
        _isGliding = true;
        SetValue(PlaceProperty, target);
        BeginAnimation(PlaceProperty, glide);
    }

    private static ToggleButton? Find(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ToggleButton { IsChecked: true } chosen)
            {
                return chosen;
            }

            if (Find(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if ((Rect)GetValue(PlaceProperty) is { IsEmpty: false } place)
        {
            drawingContext.DrawRectangle(Brush, null, place);
        }
    }
}
