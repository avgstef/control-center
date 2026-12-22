using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using avgstef.App.ViewModels;
using avgstef.Core.Hud;
using avgstef.Resources.Controls;

namespace avgstef.App.Views;

public partial class OverlayContent : UserControl
{
    public OverlayContent() => InitializeComponent();
}

public partial class OverlayView : UserControl
{
    private const double Edge = 24;
    private readonly TranslateTransform _place = new();
    private OverlayViewModel? _model;

    public OverlayView()
    {
        InitializeComponent();
        Preview.RenderTransform = _place;
        DataContextChanged += (_, _) => Attach(DataContext as OverlayViewModel);
        Unloaded += (_, _) => Attach(null);
        Loaded += (_, _) => Attach(DataContext as OverlayViewModel);
    }

    private void Attach(OverlayViewModel? model)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = model;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }

        Arrange(false);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) => Arrange(true);

    private void OnStageSizeChanged(object sender, SizeChangedEventArgs e) => Arrange(false);

    /// <summary>Glides the preview to the chosen corner, as the real overlay does.</summary>
    private void Arrange(bool animate)
    {
        if (_model is null || Stage.ActualWidth <= 0)
        {
            return;
        }

        var corner = (OverlayCorner)_model.CornerIndex;
        var x = corner is OverlayCorner.TopLeft or OverlayCorner.BottomLeft ? Edge : Stage.ActualWidth - Preview.ActualWidth - Edge;
        var y = corner is OverlayCorner.TopLeft or OverlayCorner.TopRight ? Edge : Stage.ActualHeight - Preview.ActualHeight - Edge;
        Move(TranslateTransform.XProperty, x, animate);
        Move(TranslateTransform.YProperty, y, animate);
        Preview.BeginAnimation(OpacityProperty, new DoubleAnimation(_model.IsEnabled ? _model.PreviewOpacity : 0.35, TimeSpan.FromMilliseconds(200)));
    }

    private void Move(DependencyProperty property, double to, bool animate)
    {
        if (!animate || !MotionSettings.AnimationsEnabled)
        {
            _place.BeginAnimation(property, null);
            _place.SetValue(property, to);
            return;
        }

        _place.BeginAnimation(property, new DoubleAnimation(to, MotionSettings.Scale(TimeSpan.FromMilliseconds(620))) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 } });
    }
}
