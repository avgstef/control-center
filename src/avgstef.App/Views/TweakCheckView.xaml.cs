using System.Windows;
using System.Windows.Controls;
using avgstef.App.ViewModels;

namespace avgstef.App.Views;

public partial class TweakCheckView : UserControl
{
    public TweakCheckView() => InitializeComponent();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && DataContext is TweakCheckViewModel page)
        {
            e.Handled = true;
            _ = page.ReadFileAsync(files[0]);
        }
    }
}
