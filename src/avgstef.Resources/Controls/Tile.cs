using System.Windows;

namespace avgstef.Resources.Controls;

/// <summary>
/// Attached settings for graphical tiles (the <c>TabTile</c> style): an icon key and a short caption under the label.
/// </summary>
public static class Tile
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(Tile), new PropertyMetadata(null));

    public static readonly DependencyProperty CaptionProperty = DependencyProperty.RegisterAttached(
        "Caption", typeof(string), typeof(Tile), new PropertyMetadata(null));

    public static string? GetIcon(DependencyObject element) => (string?)element.GetValue(IconProperty);

    public static void SetIcon(DependencyObject element, string? value) => element.SetValue(IconProperty, value);

    public static string? GetCaption(DependencyObject element) => (string?)element.GetValue(CaptionProperty);

    public static void SetCaption(DependencyObject element, string? value) => element.SetValue(CaptionProperty, value);
}
