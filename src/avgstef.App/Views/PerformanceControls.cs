using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using avgstef.App.Hud;
using avgstef.Core.Performance;
using avgstef.Resources.Controls;

namespace avgstef.App.Views;

/// <summary>A fan curve with points to drag, or to move with the arrow keys, and a mark at the temperature of this moment.</summary>
public sealed class FanCurveEditor : FrameworkElement
{
    public static readonly DependencyProperty SettingProperty = DependencyProperty.Register(
        nameof(Setting), typeof(FanSetting), typeof(FanCurveEditor), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((FanCurveEditor)d).Bend(e.OldValue as FanSetting, e.NewValue as FanSetting)));

    // How far the curve is on its way from the last one to this one, 1 when it is there.
    private static readonly DependencyProperty WayProperty = DependencyProperty.Register(
        "Way", typeof(double), typeof(FanCurveEditor), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TemperatureProperty = DependencyProperty.Register(
        nameof(Temperature), typeof(double), typeof(FanCurveEditor), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Runs after a point was moved.</summary>
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(FanCurveEditor));

    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(FanCurveEditor), new FrameworkPropertyMetadata(Brushes.Orange, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line), typeof(Brush), typeof(FanCurveEditor), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(Brush), typeof(FanCurveEditor), new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double LeftSpace = 42;
    private const double BottomSpace = 24;
    private const double TopSpace = 12;
    private const double RightSpace = 14;
    private IReadOnlyList<FanPoint> _from = [];
    private int _held = -1;
    private int _chosen;
    private int _hover = -1;

    public FanCurveEditor()
    {
        Focusable = true;
        FocusVisualStyle = null;
        MinHeight = 200;
        Cursor = Cursors.Arrow;
    }

    public FanSetting? Setting { get => (FanSetting?)GetValue(SettingProperty); set => SetValue(SettingProperty, value); }

    public double Temperature { get => (double)GetValue(TemperatureProperty); set => SetValue(TemperatureProperty, value); }

    public ICommand? Command { get => (ICommand?)GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    public Brush Text { get => (Brush)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Another curve is not just there: the line bends into it, so the difference can be seen.</summary>
    private void Bend(FanSetting? old, FanSetting? next)
    {
        // The page is also brought up to date for other reasons. The way to the same curve goes on.
        if (old is not null && next is not null && old.Curve.SequenceEqual(next.Curve))
        {
            return;
        }

        _from = old is not null && next is not null && old.Curve.Count == next.Curve.Count ? Shown(old.Curve) : [];
        BeginAnimation(WayProperty, _from.Count > 0 && IsLoaded && _held < 0 && MotionSettings.CanMove
            ? new DoubleAnimation(0, 1, MotionSettings.Scale(TimeSpan.FromMilliseconds(380))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop }
            : null);
    }

    /// <summary>The curve as it is drawn right now.</summary>
    private List<FanPoint> Shown(IReadOnlyList<FanPoint> curve)
    {
        var way = (double)GetValue(WayProperty);
        return way >= 1 || _from.Count != curve.Count
            ? [.. curve]
            : curve.Select((p, i) => new FanPoint(_from[i].Temperature + ((p.Temperature - _from[i].Temperature) * way), _from[i].Speed + ((p.Speed - _from[i].Speed) * way))).ToList();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Setting is not { Curve.Count: > 1 } setting || ActualWidth < 100 || ActualHeight < 80)
        {
            return;
        }

        var grid = new Pen(Line, 1);
        for (var speed = 0; speed <= 100; speed += 25)
        {
            var y = Math.Round(Place(20, speed).Y) + 0.5;
            drawingContext.DrawLine(grid, new Point(LeftSpace, y), new Point(ActualWidth - RightSpace, y));
            Write(drawingContext, speed + "%", new Point(0, y - 8), LeftSpace - 8, TextAlignment.Right);
        }

        for (var temperature = 20; temperature <= 100; temperature += 20)
        {
            Write(drawingContext, temperature + "°", new Point(Place(temperature, 0).X - 20, ActualHeight - BottomSpace + 6), 40, TextAlignment.Center);
        }

        var curve = Shown(setting.Curve);
        var points = curve.Select(p => Place(p.Temperature, p.Speed)).ToList();
        points.Insert(0, new Point(LeftSpace, points[0].Y));
        points.Add(new Point(ActualWidth - RightSpace, points[^1].Y));
        var line = new StreamGeometry();
        using (var draw = line.Open())
        {
            draw.BeginFigure(points[0], false, false);
            draw.PolyLineTo(points.Skip(1).ToList(), true, true);
        }

        var area = new StreamGeometry();
        using (var draw = area.Open())
        {
            draw.BeginFigure(new Point(points[0].X, ActualHeight - BottomSpace), true, true);
            draw.PolyLineTo(points, false, false);
            draw.LineTo(new Point(points[^1].X, ActualHeight - BottomSpace), false, false);
        }

        drawingContext.PushOpacity(0.16);
        drawingContext.DrawGeometry(Accent, null, area);
        drawingContext.Pop();
        drawingContext.DrawGeometry(null, new Pen(Accent, 2.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);

        if (double.IsFinite(Temperature))
        {
            var now = Math.Clamp(Temperature, FanSetting.MinTemperature, FanSetting.MaxTemperature);
            var at = Place(now, FanSetting.Evaluate(curve, now));
            drawingContext.DrawLine(new Pen(Text, 1) { DashStyle = new DashStyle([3, 4], 0) }, new Point(at.X, TopSpace), new Point(at.X, ActualHeight - BottomSpace));
            drawingContext.DrawEllipse(Text, null, at, 4, 4);
        }

        for (var i = 0; i < curve.Count; i++)
        {
            var point = Place(curve[i].Temperature, curve[i].Speed);
            var active = i == _held || i == _hover || (IsKeyboardFocused && i == _chosen);
            if (active)
            {
                drawingContext.PushOpacity(0.3);
                drawingContext.DrawEllipse(Accent, null, point, 14, 14);
                drawingContext.Pop();
                Write(drawingContext, $"{curve[i].Temperature:0}°  {curve[i].Speed:0}%", new Point(Math.Clamp(point.X - 45, 0, ActualWidth - 90), point.Y < 40 ? point.Y + 16 : point.Y - 34), 90, TextAlignment.Center);
            }

            drawingContext.DrawEllipse(Brushes.White, new Pen(Accent, 2.5), point, 6, 6);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _held = Near(e.GetPosition(this));
        if (_held >= 0)
        {
            _chosen = _held;
            CaptureMouse();
            e.Handled = true;
        }

        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        if (_held >= 0)
        {
            Setting?.Move(_held, Value(position).Temperature, Value(position).Speed);
            InvalidateVisual();
            return;
        }

        var near = Near(position);
        Cursor = near >= 0 ? Cursors.Hand : Cursors.Arrow;
        if (near != _hover)
        {
            _hover = near;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => LetGo();

    protected override void OnLostMouseCapture(MouseEventArgs e) => LetGo();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Setting is not { } setting)
        {
            return;
        }

        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var point = setting.Curve[Math.Clamp(_chosen, 0, setting.Curve.Count - 1)];
        switch (e.Key)
        {
            case Key.Left when ctrl:
                _chosen = Math.Max(0, _chosen - 1);
                break;
            case Key.Right when ctrl:
                _chosen = Math.Min(setting.Curve.Count - 1, _chosen + 1);
                break;
            case Key.Left:
                setting.Move(_chosen, point.Temperature - 1, point.Speed);
                break;
            case Key.Right:
                setting.Move(_chosen, point.Temperature + 1, point.Speed);
                break;
            case Key.Up:
                setting.Move(_chosen, point.Temperature, point.Speed + 1);
                break;
            case Key.Down:
                setting.Move(_chosen, point.Temperature, point.Speed - 1);
                break;
            default:
                return;
        }

        e.Handled = true;
        InvalidateVisual();
        if (!ctrl)
        {
            Command?.Execute(null);
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    private void LetGo()
    {
        if (_held >= 0)
        {
            _held = -1;
            ReleaseMouseCapture();
            InvalidateVisual();
            Command?.Execute(null);
        }
    }

    private int Near(Point position)
    {
        if (Setting is not { } setting)
        {
            return -1;
        }

        var best = setting.Curve.Select((p, i) => (Index: i, Distance: (Place(p.Temperature, p.Speed) - position).Length)).MinBy(p => p.Distance);
        return best.Distance < 18 ? best.Index : -1;
    }

    /// <summary>The point that looks held, for recordings; -1 for none.</summary>
    internal int Held
    {
        set
        {
            _held = value;
            InvalidateVisual();
        }
    }

    internal Point PlaceOf(FanPoint point) => Place(point.Temperature, point.Speed);

    private Point Place(double temperature, double speed) => new(
        LeftSpace + ((temperature - FanSetting.MinTemperature) / (FanSetting.MaxTemperature - FanSetting.MinTemperature) * (ActualWidth - LeftSpace - RightSpace)),
        TopSpace + ((1 - (speed / 100)) * (ActualHeight - TopSpace - BottomSpace)));

    private (double Temperature, double Speed) Value(Point position) => (
        FanSetting.MinTemperature + ((position.X - LeftSpace) / Math.Max(1, ActualWidth - LeftSpace - RightSpace) * (FanSetting.MaxTemperature - FanSetting.MinTemperature)),
        (1 - ((position.Y - TopSpace) / Math.Max(1, ActualHeight - TopSpace - BottomSpace))) * 100);

    private void Write(DrawingContext drawingContext, string text, Point at, double width, TextAlignment alignment)
    {
        var family = TryFindResource("Font.Display") as FontFamily ?? new FontFamily("Segoe UI");
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 12, Text, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = width,
            TextAlignment = alignment,
        };
        drawingContext.DrawText(formatted, at);
    }
}

/// <summary>Two frame rate graphs on the same scale: before in grey, after in the accent colour.</summary>
public sealed class FrameGraph : FrameworkElement
{
    public static readonly DependencyProperty BeforeProperty = Register(nameof(Before), typeof(IEnumerable), null, (d, _) => ((FrameGraph)d).Run());
    public static readonly DependencyProperty AfterProperty = Register(nameof(After), typeof(IEnumerable), null, (d, _) => ((FrameGraph)d).Run());
    public static readonly DependencyProperty AccentProperty = Register(nameof(Accent), typeof(Brush), Brushes.Orange);
    public static readonly DependencyProperty QuietProperty = Register(nameof(Quiet), typeof(Brush), Brushes.Gray);
    public static readonly DependencyProperty LineProperty = Register(nameof(Line), typeof(Brush), Brushes.DimGray);

    // How much of the lines is drawn, from the left.
    private static readonly DependencyProperty DrawnProperty = Register("Drawn", typeof(double), 1.0);

    public FrameGraph() => Loaded += (_, _) => Run();

    public IEnumerable? Before { get => (IEnumerable?)GetValue(BeforeProperty); set => SetValue(BeforeProperty, value); }

    public IEnumerable? After { get => (IEnumerable?)GetValue(AfterProperty); set => SetValue(AfterProperty, value); }

    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    public Brush Quiet { get => (Brush)GetValue(QuietProperty); set => SetValue(QuietProperty, value); }

    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var before = Before?.Cast<double>().ToList() ?? [];
        var after = After?.Cast<double>().ToList() ?? [];
        var all = before.Concat(after).ToList();
        if (all.Count == 0 || ActualWidth < 60 || ActualHeight < 40)
        {
            return;
        }

        const double left = 38;
        var step = all.Max() switch { > 400 => 200, > 200 => 100, > 100 => 50, > 40 => 20, _ => 10 };
        var top = Math.Ceiling(all.Max() * 1.08 / step) * step;
        for (double value = 0; value <= top; value += step)
        {
            var y = Math.Round((1 - (value / top)) * (ActualHeight - 16)) + 8.5;
            drawingContext.DrawLine(new Pen(Line, 1), new Point(left, y), new Point(ActualWidth, y));
            var label = new FormattedText(value.ToString("0", CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Quiet, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawingContext.DrawText(label, new Point(left - 8 - label.Width, y - (label.Height / 2)));
        }

        // The lines run from the left like the scene they were measured in.
        drawingContext.PushClip(new RectangleGeometry(new Rect(left - 2, 0, ((ActualWidth - left) * (double)GetValue(DrawnProperty)) + 4, ActualHeight)));
        Draw(before, Quiet, 1.6);
        Draw(after, Accent, 2.2);
        drawingContext.Pop();

        void Draw(List<double> values, Brush brush, double thickness)
        {
            if (values.Count < 2)
            {
                return;
            }

            var line = new StreamGeometry();
            using (var draw = line.Open())
            {
                Point At(int i) => new(left + (i * (ActualWidth - left) / (values.Count - 1)), ((1 - (values[i] / top)) * (ActualHeight - 16)) + 8);
                draw.BeginFigure(At(0), false, false);
                draw.PolyLineTo(Enumerable.Range(1, values.Count - 1).Select(At).ToList(), true, true);
            }

            drawingContext.DrawGeometry(null, new Pen(brush, thickness) { LineJoin = PenLineJoin.Round }, line);
        }
    }

    private void Run()
    {
        if (IsLoaded && MotionSettings.CanMove)
        {
            BeginAnimation(DrawnProperty, new DoubleAnimation(0, 1, MotionSettings.Scale(TimeSpan.FromMilliseconds(1100))) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop });
        }
    }

    private static DependencyProperty Register(string name, Type type, object? standard, PropertyChangedCallback? changed = null)
        => DependencyProperty.Register(name, type, typeof(FrameGraph), new FrameworkPropertyMetadata(standard, FrameworkPropertyMetadataOptions.AffectsRender, changed));
}

/// <summary>A button that listens for the next keys and turns them into a shortcut. Esc cancels, Backspace removes it.</summary>
public sealed class ShortcutBox : Button
{
    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register(
        nameof(Shortcut), typeof(string), typeof(ShortcutBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ShortcutBox)d).ShowText()));

    private bool _isListening;

    public ShortcutBox()
    {
        ShowText();
        Click += (_, _) => Listen(!_isListening);
        LostKeyboardFocus += (_, _) => Listen(false);
        Unloaded += (_, _) => Listen(false);
    }

    /// <summary>True while any box waits for keys; the existing shortcuts are off meanwhile.</summary>
    public static event EventHandler<bool>? ListeningChanged;

    public string Shortcut { get => (string)GetValue(ShortcutProperty); set => SetValue(ShortcutProperty, value); }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_isListening)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        if (key == Key.Escape)
        {
            Listen(false);
        }
        else if (key is Key.Back or Key.Delete)
        {
            Shortcut = string.Empty;
            Listen(false);
        }
        else if (Core.Hud.Hotkeys.Clean(ShortcutCenter.Describe(Keyboard.Modifiers, key)) is { Length: > 0 } shortcut)
        {
            Shortcut = shortcut;
            Listen(false);
        }
        else
        {
            Content = "Add Ctrl or Alt";
        }
    }

    private void Listen(bool on)
    {
        if (_isListening == on)
        {
            return;
        }

        _isListening = on;
        ListeningChanged?.Invoke(this, on);
        ShowText();
    }

    private void ShowText() => Content = _isListening ? "Press keys" : string.IsNullOrEmpty(Shortcut) ? "None" : Shortcut.Replace("+", " + ", StringComparison.Ordinal);
}
