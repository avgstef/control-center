using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace avgstef.Resources.Controls;

/// <summary>
/// A small "?" button that opens a help bubble next to it: <c>&lt;ui:Hint Title="…" Content="…" /&gt;</c>.
/// Click or Space opens it, clicking anywhere else or Esc closes it.
/// </summary>
[TemplatePart(Name = "PART_Toggle", Type = typeof(ToggleButton))]
[TemplatePart(Name = "PART_Popup", Type = typeof(Popup))]
public sealed class Hint : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Hint), new PropertyMetadata(null));

    private ToggleButton? _toggle;
    private Popup? _popup;

    static Hint()
    {
        FocusableProperty.OverrideMetadata(typeof(Hint), new FrameworkPropertyMetadata(false));
    }

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public override void OnApplyTemplate()
    {
        if (_popup is not null)
        {
            _popup.Opened -= OnOpened;
            _popup.Closed -= OnClosed;
        }

        base.OnApplyTemplate();
        _toggle = GetTemplateChild("PART_Toggle") as ToggleButton;
        _popup = GetTemplateChild("PART_Popup") as Popup;
        if (_popup is not null)
        {
            _popup.Opened += OnOpened;
            _popup.Closed += OnClosed;
        }
    }

    // While open, the toggle ignores the mouse: otherwise the click that closes the popup would reopen it at once.
    private void OnOpened(object? sender, EventArgs e)
    {
        if (_toggle is not null)
        {
            _toggle.IsHitTestVisible = false;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_toggle is not null)
        {
            _toggle.IsChecked = false;
            _toggle.IsHitTestVisible = true;
        }
    }
}
