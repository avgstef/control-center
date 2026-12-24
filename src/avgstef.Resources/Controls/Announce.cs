using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace avgstef.Resources.Controls;

/// <summary>
/// Reads a text out to people who use a screen reader when it changes, without moving the focus. Bind it to the same value
/// as the text: <c>ui:Announce.Of="{Binding Message}"</c>.
/// </summary>
public static class Announce
{
    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached(
        "Of", typeof(object), typeof(Announce), new PropertyMetadata(null, OnChanged));

    public static object? GetOf(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(OfProperty);
    }

    public static void SetOf(DependencyObject element, object? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(OfProperty, value);
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        AutomationProperties.SetLiveSetting(element, AutomationLiveSetting.Polite);
        if (e.NewValue is not string { Length: > 0 } || !AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            return;
        }

        // The text itself is bound separately and may change a moment later.
        element.Dispatcher.BeginInvoke(() =>
        {
            if (element.IsVisible)
            {
                UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        });
    }
}
