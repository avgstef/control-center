using System.Windows;
using System.Windows.Controls;

namespace avgstef.App.Views;

public partial class WidgetsView : UserControl
{
    public WidgetsView() => InitializeComponent();

    /// <summary>Two columns while they stay readable, one column in a narrow window.</summary>
    private void OnRoomChanged(object sender, SizeChangedEventArgs e) => Cards.Width = e.NewSize.Width >= 640 ? 968 : 484;

    /// <summary>Gets avgstef out of the way, so the widgets can be seen and placed.</summary>
    private void OnShowDesktop(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is { } window)
        {
            SystemCommands.MinimizeWindow(window);
        }
    }
}
