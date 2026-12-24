using System.Windows;
using System.Windows.Controls;

namespace avgstef.Resources.Controls;

/// <summary>
/// Shows its children in equal columns, all in one row while they fit. When each would get less than
/// <see cref="MinItemWidth"/>, the row is folded in half, so four become two by two and never three and one.
/// </summary>
public sealed class FitGrid : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(FitGrid), new FrameworkPropertyMetadata(160d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty RowGapProperty = DependencyProperty.Register(
        nameof(RowGap), typeof(double), typeof(FitGrid), new FrameworkPropertyMetadata(16d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(
        nameof(MaxColumns), typeof(int), typeof(FitGrid), new FrameworkPropertyMetadata(int.MaxValue, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double RowGap
    {
        get => (double)GetValue(RowGapProperty);
        set => SetValue(RowGapProperty, value);
    }

    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    /// <summary>How many columns fit.</summary>
    public static int ColumnsFor(int items, double width, double minItemWidth, int maxColumns = int.MaxValue)
    {
        var columns = Math.Max(Math.Min(items, maxColumns), 1);
        while (columns > 1 && width / columns < minItemWidth)
        {
            columns = (columns + 1) / 2;
        }

        return columns;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown();
        var columns = ColumnsFor(shown.Count, availableSize.Width, MinItemWidth, MaxColumns);
        double height = 0, widest = 0;
        foreach (var row in shown.Chunk(columns))
        {
            foreach (var child in row)
            {
                child.Measure(new Size(availableSize.Width / columns, double.PositiveInfinity));
                widest = Math.Max(widest, child.DesiredSize.Width);
            }

            height += row.Max(c => c.DesiredSize.Height) + (height > 0 ? RowGap : 0);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? widest * columns : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown();
        var columns = ColumnsFor(shown.Count, finalSize.Width, MinItemWidth, MaxColumns);
        var width = finalSize.Width / columns;
        double top = 0;
        foreach (var row in shown.Chunk(columns))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++)
            {
                row[i].Arrange(new Rect(i * width, top, width, height));
            }

            top += height + RowGap;
        }

        return finalSize;
    }

    private List<UIElement> Shown() => [.. InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed)];
}
