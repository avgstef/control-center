using avgstef.Core.Gaming;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using avgstef.App.Services;
using avgstef.Core.Hud;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Hud;

/// <summary>Draws a crosshair from its settings; used on the screen and for the preview.</summary>
public sealed class CrosshairDrawing : FrameworkElement
{
    public static readonly DependencyProperty ConfigProperty = DependencyProperty.Register(
        nameof(Config), typeof(CrosshairConfig), typeof(CrosshairDrawing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>One crosshair pixel in device-independent units.</summary>
    public static readonly DependencyProperty PixelProperty = DependencyProperty.Register(
        nameof(Pixel), typeof(double), typeof(CrosshairDrawing), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public CrosshairConfig? Config { get => (CrosshairConfig?)GetValue(ConfigProperty); set => SetValue(ConfigProperty, value); }

    public double Pixel { get => (double)GetValue(PixelProperty); set => SetValue(PixelProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Config is not { } config)
        {
            return;
        }

        var fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(config.Color));
        fill.Freeze();
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        drawingContext.PushOpacity(config.Opacity / 100.0);
        foreach (var outline in config.Outline ? new[] { true, false } : [false])
        {
            var brush = outline ? Brushes.Black : (Brush)fill;
            var grow = outline ? 1.0 : 0;
            foreach (var (left, top, width, height) in config.Bars())
            {
                drawingContext.DrawRectangle(brush, null, new Rect(middle.X + ((left - grow) * Pixel), middle.Y + ((top - grow) * Pixel), (width + (2 * grow)) * Pixel, (height + (2 * grow)) * Pixel));
            }

            if (config.Shape == CrosshairShape.Dot)
            {
                var radius = ((config.Size / 2.0) + grow) * Pixel;
                drawingContext.DrawEllipse(brush, null, middle, radius, radius);
            }
            else if (config.Shape == CrosshairShape.Circle)
            {
                var radius = (config.Gap + config.Size) * Pixel;
                drawingContext.DrawEllipse(null, new Pen(brush, (config.Thickness + (2 * grow)) * Pixel), middle, radius, radius);
            }
        }

        drawingContext.Pop();
    }
}

/// <summary>Shows the crosshair in the middle of the game's screen. Clicks go through it and the game is not touched.</summary>
public sealed class CrosshairService : IDisposable, IMatchPausable
{
    private bool _isPaused;

    private const double Side = 201;

    private readonly HudConfigStore _config;
    private readonly GameBoostService _boost;
    private readonly DispatcherTimer _onTop;
    private Window? _window;
    private CrosshairDrawing? _drawing;
    private bool _isAway;

    public CrosshairService(HudConfigStore config, GameBoostService boost)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _onTop = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _onTop.Tick += (_, _) => Place();
    }

    public bool IsShown => _window is not null;

    public void Start()
    {
        _config.Changed += (_, _) => Apply();
        _boost.StateChanged += (_, _) => Apply();
        Apply();
    }

    /// <summary>Hidden for a clean match, without touching the user's switch.</summary>
    public bool IsPaused
    {
        get => _isPaused;
        set
        {
            _isPaused = value;
            Apply();
        }
    }

    public void Toggle() => _config.Update(c => c.Crosshair.Enabled = !c.Crosshair.Enabled);

    public void Dispose() => Hide();

    private void Apply()
    {
        var crosshair = _config.Current.Crosshair;
        if (_isPaused || !crosshair.Enabled || (crosshair.OnlyInGames && !_boost.IsGameRunning))
        {
            Hide();
            return;
        }

        if (_window is null)
        {
            _drawing = new CrosshairDrawing { Width = Side, Height = Side, SnapsToDevicePixels = true };
            _window = HudWindows.Create(_drawing, topmost: true);
            _window.UseLayoutRounding = false;
            HudWindows.MakeClickThrough(_window);
            _window.Show();
            _onTop.Start();
        }

        _drawing!.Config = crosshair;
        Place();
    }

    private void Place()
    {
        if (_window is null || _drawing is null)
        {
            return;
        }

        var other = GameScreen.Find(_boost);
        if (other is not null)
        {
            HudWindows.BringTo(_window, other);
        }
        else if (_isAway)
        {
            HudWindows.MoveTo(_window, 0, 0);
        }

        _isAway = other is not null;
        var scale = VisualTreeHelper.GetDpi(_window).DpiScaleX;
        _drawing.Pixel = 1 / scale;

        // The middle of the screen lies between two pixels, so the window sits on whole pixels around it.
        var side = Math.Ceiling(Side * scale / 2) * 2;
        _drawing.Width = _drawing.Height = side / scale;
        if (other is not null)
        {
            _window.UpdateLayout();
            var (x, y) = other.Area.Middle((int)side);
            HudWindows.MoveTo(_window, x, y);
            HudWindows.BringToTop(_window);
            return;
        }

        _window.Left = Math.Round(((SystemParameters.PrimaryScreenWidth * scale) - side) / 2) / scale;
        _window.Top = Math.Round(((SystemParameters.PrimaryScreenHeight * scale) - side) / 2) / scale;
        HudWindows.BringToTop(_window);
    }

    private void Hide()
    {
        _onTop.Stop();
        _window?.Close();
        _window = null;
        _drawing = null;
    }
}

/// <summary>Registers the shortcuts from the settings and does what they say.</summary>
public sealed class ShortcutCenter : IDisposable
{
    private readonly HotkeyService _keys;
    private readonly HudConfigStore _config;
    private readonly ILogger<ShortcutCenter> _logger;
    private readonly Dictionary<HotkeyAction, (string Text, IDisposable? Registration)> _registered = [];
    private Dictionary<HotkeyAction, Action> _actions = [];
    private bool _paused;

    public ShortcutCenter(HotkeyService keys, HudConfigStore config, ILogger<ShortcutCenter> logger)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Raised after shortcuts were registered again.</summary>
    public event EventHandler? Changed;

    public void Start(Dictionary<HotkeyAction, Action> actions)
    {
        _actions = actions ?? throw new ArgumentNullException(nameof(actions));
        _config.Changed += (_, _) => Apply();
        Apply();
    }

    /// <summary>False when another program already uses the shortcut.</summary>
    public bool Works(HotkeyAction action) => !_registered.TryGetValue(action, out var entry) || entry.Text.Length == 0 || entry.Registration is not null;

    /// <summary>Lets go of every shortcut while a new one is being typed.</summary>
    public void Pause(bool paused)
    {
        _paused = paused;
        Apply();
    }

    public void Dispose()
    {
        foreach (var (_, registration) in _registered.Values)
        {
            registration?.Dispose();
        }

        _registered.Clear();
    }

    /// <summary>"Ctrl+Shift+K" as WPF names it, or null.</summary>
    public static (ModifierKeys Modifiers, Key Key)? Parse(string text)
    {
        if (string.IsNullOrEmpty(Hotkeys.Clean(text)))
        {
            return null;
        }

        var parts = text.Split('+');
        var modifiers = ModifierKeys.None;
        foreach (var part in parts[..^1])
        {
            modifiers |= part switch { "Ctrl" => ModifierKeys.Control, "Alt" => ModifierKeys.Alt, "Shift" => ModifierKeys.Shift, _ => ModifierKeys.Windows };
        }

        var name = parts[^1].Length == 1 && char.IsDigit(parts[^1][0]) ? "D" + parts[^1] : parts[^1];
        return Enum.TryParse<Key>(name, ignoreCase: true, out var key) && key != Key.None ? (modifiers, key) : null;
    }

    public static string Describe(ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>();
        void Add(ModifierKeys modifier, string name)
        {
            if (modifiers.HasFlag(modifier))
            {
                parts.Add(name);
            }
        }

        Add(ModifierKeys.Control, "Ctrl");
        Add(ModifierKeys.Alt, "Alt");
        Add(ModifierKeys.Shift, "Shift");
        Add(ModifierKeys.Windows, "Win");
        parts.Add(key is >= Key.D0 and <= Key.D9 ? key.ToString()[1..] : key.ToString());
        return string.Join('+', parts);
    }

    private void Apply()
    {
        var wanted = _config.Current.Shortcuts;
        foreach (var action in _actions.Keys)
        {
            var text = _paused ? string.Empty : wanted.GetValueOrDefault(action, string.Empty);
            if (_registered.TryGetValue(action, out var entry) && entry.Text == text)
            {
                continue;
            }

            entry.Registration?.Dispose();
            _registered[action] = (text, null);
        }

        // Second pass, so two actions can swap their shortcuts.
        foreach (var action in _actions.Keys)
        {
            var (text, registration) = _registered[action];
            if (registration is null && Parse(text) is { } keys)
            {
                registration = _keys.Register(keys.Modifiers, keys.Key, _actions[action]);
                _registered[action] = (text, registration);
                if (registration is null)
                {
                    _logger.LogInformation("{Shortcut} is used by another program", text);
                }
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
