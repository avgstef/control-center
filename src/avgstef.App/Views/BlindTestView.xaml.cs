using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using avgstef.App.ViewModels;
using avgstef.Resources.Controls;
using Microsoft.Win32;

namespace avgstef.App.Views;

public partial class BlindPrompt : UserControl
{
    public BlindPrompt() => InitializeComponent();
}

public partial class BlindTestView : UserControl
{
    private BlindTestViewModel? _model;
    private bool _wasSwitching;

    public BlindTestView()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach(DataContext as BlindTestViewModel);
        Unloaded += (_, _) => Attach(null);
    }

    private void Attach(BlindTestViewModel? model)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = model;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
            ShowVerdict();
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model is null)
        {
            return;
        }

        if (_model.IsSwitching != _wasSwitching)
        {
            _wasSwitching = _model.IsSwitching;
            Shut(_wasSwitching);
        }

        ShowVerdict();
    }

    private void Shut(bool closed)
    {
        var time = TimeSpan.FromMilliseconds(MotionSettings.AnimationsEnabled ? 260 : 1);
        var animation = new DoubleAnimation(closed ? 1.02 : 0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        ShutTop.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        ShutBottom.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private void ShowVerdict()
    {
        var (yes, no) = (_model!.CanTell, _model.CannotTell);
        Fade(Yes, yes);
        Fade(No, no);
        ResultWords.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, yes || no ? new SolidColorBrush(Color.FromRgb(0x0B, 0x0D, 0x12)) : FindResource("Brush.TextPrimary"));
    }

    private static void Fade(UIElement element, bool shown)
        => element.BeginAnimation(OpacityProperty, new DoubleAnimation(shown ? 1 : 0, TimeSpan.FromMilliseconds(MotionSettings.AnimationsEnabled ? 420 : 1)));

    private void OnSaveCard(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Save result card", Filter = "Picture (*.png)|*.png", FileName = "avgstef blind test.png", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        const double scale = 2;
        var picture = new RenderTargetBitmap((int)(ResultCard.ActualWidth * scale), (int)(ResultCard.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(ResultCard), null, new Rect(0, 0, ResultCard.ActualWidth, ResultCard.ActualHeight));
        }

        picture.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        try
        {
            using var file = File.Create(dialog.FileName);
            encoder.Save(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"The picture could not be saved. {ex.Message}", AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
