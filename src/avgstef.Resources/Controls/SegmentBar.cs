using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace avgstef.Resources.Controls;

/// <summary>A row (or grid) of choices with one glowing marker that slides to the chosen one.</summary>
public sealed class SegmentBar : Grid
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(SegmentBar), new PropertyMetadata(null, (d, _) => ((SegmentBar)d).Rebuild()));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(SegmentBar),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((SegmentBar)d).MoveMarker(true)));

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(SegmentBar), new PropertyMetadata(0, (d, _) => ((SegmentBar)d).Rebuild()));

    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.Register(
        nameof(ItemHeight), typeof(double), typeof(SegmentBar), new PropertyMetadata(44.0, (d, _) => ((SegmentBar)d).Rebuild()));

    private readonly TranslateTransform _shift = new();
    private readonly List<Button> _buttons = [];
    private Border? _marker;
    private int _columns = 1;

    public SegmentBar() => SizeChanged += (_, _) => MoveMarker(false);

    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }

    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }

    /// <summary>Choices per row; 0 puts all of them in one row.</summary>
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }

    public double ItemHeight { get => (double)GetValue(ItemHeightProperty); set => SetValue(ItemHeightProperty, value); }

    private void Rebuild()
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();
        _buttons.Clear();
        var items = ItemsSource?.Cast<object>().Select(o => o?.ToString() ?? string.Empty).ToList() ?? [];
        if (items.Count == 0)
        {
            return;
        }

        _columns = Columns > 0 ? Columns : items.Count;
        var rows = (items.Count + _columns - 1) / _columns;
        for (var i = 0; i < _columns; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition());
        }

        for (var i = 0; i < rows; i++)
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(ItemHeight) });
        }

        var track = new Border { CornerRadius = new CornerRadius(10) };
        track.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceRaised");
        SetColumnSpan(track, _columns);
        SetRowSpan(track, rows);
        Children.Add(track);

        _marker = new Border { CornerRadius = new CornerRadius(10), RenderTransform = _shift };
        _marker.SetResourceReference(Border.BackgroundProperty, "Brush.Accent");
        _marker.SetResourceReference(EffectProperty, "Effect.AccentGlow");
        Children.Add(_marker);

        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var button = new Button { Content = items[i] };
            button.SetResourceReference(StyleProperty, "Button.Segment");
            AutomationProperties.SetName(button, items[i]);
            button.Click += (_, _) => SetCurrentValue(SelectedIndexProperty, index);
            SetColumn(button, i % _columns);
            SetRow(button, i / _columns);
            _buttons.Add(button);
            Children.Add(button);
        }

        MoveMarker(false);
    }

    private void MoveMarker(bool animate)
    {
        if (_marker is null)
        {
            return;
        }

        var index = Math.Clamp(SelectedIndex, 0, Math.Max(0, _buttons.Count - 1));
        for (var i = 0; i < _buttons.Count; i++)
        {
            _buttons[i].SetResourceReference(Control.ForegroundProperty, i == index ? "Brush.TextOnAccent" : "Brush.TextPrimary");
        }

        Slide(TranslateTransform.XProperty, index % _columns * (ActualWidth / _columns), animate);
        Slide(TranslateTransform.YProperty, index / _columns * ItemHeight, animate);
    }

    private void Slide(DependencyProperty property, double target, bool animate)
    {
        if (!animate || !MotionSettings.AnimationsEnabled || !IsLoaded)
        {
            _shift.BeginAnimation(property, null);
            _shift.SetValue(property, target);
            return;
        }

        _shift.BeginAnimation(property, new DoubleAnimation(target, MotionSettings.Scale(TimeSpan.FromMilliseconds(460)))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 },
        });
    }
}
