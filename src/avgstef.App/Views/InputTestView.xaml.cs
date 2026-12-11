using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using avgstef.App.ViewModels;

namespace avgstef.App.Views;

/// <summary>Forwards raw mouse counting and key presses to the input tester; the logic lives in the view model.</summary>
public partial class InputTestView : UserControl
{
    public InputTestView()
    {
        InitializeComponent();
        Unloaded += (_, _) => (DataContext as InputTestViewModel)?.Meter.Stop();
    }

    private InputTestViewModel? ViewModel => DataContext as InputTestViewModel;

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        if (IsVisible)
        {
            vm.Meter.Start(this);
        }
        else
        {
            vm.Meter.Stop();
            vm.ReleaseAll();
        }
    }

    private static string KeyName(KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };
        return key.ToString();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        ViewModel?.KeyDown(KeyName(e), e.IsRepeat);

        // Keep keys inside the test box (Tab would move focus away, Alt would open the window menu), but let Alt+F4 close the window.
        e.Handled = !(e.Key == Key.System && e.SystemKey == Key.F4);
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        ViewModel?.KeyUp(KeyName(e));
        e.Handled = true;
    }

    private void OnKeyboardBoxMouseDown(object sender, MouseButtonEventArgs e)
    {
        KeyboardBox.Focus();
        Keyboard.Focus(KeyboardBox);
    }

    private void OnKeyboardBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e) => ViewModel?.ReleaseAll();
}
