using System.Windows;
using System.Windows.Controls;

namespace avgstef.Resources.Controls;

/// <summary>One row of covers that always keep the shape of a game cover: a wide window shows more, a narrow one fewer.</summary>
public sealed class CoverRow : Panel
{
    /// <summary>The width that suits a cover, including the gap next to it.</summary>
    public static readonly DependencyProperty SlotProperty = DependencyProperty.Register(
        nameof(Slot), typeof(double), typeof(CoverRow), new FrameworkPropertyMetadata(138.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private const int Fewest = 5;

    public double Slot { get => (double)GetValue(SlotProperty); set => SetValue(SlotProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Slot * InternalChildren.Count : availableSize.Width;
        var slot = new Size(width / Places(width), availableSize.Height);
        var height = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(slot);
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var places = Places(finalSize.Width);
        var width = finalSize.Width / places;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var shown = i < places;
            InternalChildren[i].Arrange(shown ? new Rect(i * width, 0, width, finalSize.Height) : new Rect(-10000, 0, width, finalSize.Height));
        }

        return finalSize;
    }

    private int Places(double width) => Math.Max(1, Math.Min((int)Math.Round(width / Slot), Math.Max(Fewest, InternalChildren.Count)));
}
