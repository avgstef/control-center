using System.Windows;
using System.Windows.Controls;

namespace avgstef.App.Views;

public partial class GamesView : UserControl
{
    private const double RoomForTwo = 720;

    public GamesView() => InitializeComponent();

    /// <summary>Settings and sessions sit side by side, or below each other in a narrow window.</summary>
    private void OnDetailsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var two = e.NewSize.Width >= RoomForTwo;
        Gap.Width = new GridLength(two ? 14 : 0);
        Second.Width = two ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(Side, two ? 2 : 0);
        Grid.SetRow(Side, two ? 0 : 1);
        Side.Margin = new Thickness(0, two ? 0 : 14, 0, 0);
    }
}
