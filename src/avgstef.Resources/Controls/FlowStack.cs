using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace avgstef.Resources.Controls;

/// <summary>
/// A stack whose parts glide to their new place when one above them appears, grows or goes away, so the eye can follow what
/// happened. Nothing glides while the window is resized.
/// </summary>
public sealed class FlowStack : StackPanel
{
    // Longer ways would only be a blur.
    private const double Longest = 900;

    private Dictionary<UIElement, double> _places = [];
    private double _width = double.NaN;

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = base.ArrangeOverride(arrangeSize);
        var glides = IsLoaded && MotionSettings.CanMove && Math.Abs(arrangeSize.Width - _width) < 0.5;
        _width = arrangeSize.Width;
        var places = new Dictionary<UIElement, double>(InternalChildren.Count);
        foreach (UIElement child in InternalChildren)
        {
            if (child is null || child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            var place = VisualTreeHelper.GetOffset(child).Y;
            places[child] = place;
            if (glides && child is FrameworkElement part && _places.TryGetValue(child, out var before) && Math.Abs(before - place) is > 1 and < Longest)
            {
                Motion.Follow(part, before - place);
            }
        }

        _places = places;
        return size;
    }
}
