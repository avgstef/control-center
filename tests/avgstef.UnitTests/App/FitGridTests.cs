using avgstef.Resources.Controls;

namespace avgstef.UnitTests.App;

public class FitGridTests
{
    [Theory]
    [InlineData(4, 900, 4)]
    [InlineData(4, 640, 4)]
    [InlineData(4, 396, 2)] // Home in the smallest window: four readings with 99 pixels each broke their words into letters
    [InlineData(4, 250, 1)]
    [InlineData(3, 400, 2)]
    [InlineData(0, 400, 1)]
    public void A_row_folds_before_its_items_get_too_narrow(int items, double width, int columns)
        => Assert.Equal(columns, FitGrid.ColumnsFor(items, width, 160));

    [Theory]
    [InlineData(700, 3)]
    [InlineData(480, 2)]
    public void A_row_never_gets_more_columns_than_allowed(double width, int columns)
        => Assert.Equal(columns, FitGrid.ColumnsFor(7, width, 190, maxColumns: 3));
}
