using avgstef.Core.Formatting;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>Live view of one Xbox-compatible controller slot.</summary>
public sealed class ControllerViewModel : ObservableObject
{
    public const double StickRadius = 34;
    private const double DotRadius = 7;

    private readonly IGamepadReader _reader;
    private readonly Queue<(DateTime At, double Left, double Right)> _rest = new();
    private GamepadState? _state;
    private double _leftRest;
    private double _rightRest;

    public ControllerViewModel(int index, IGamepadReader reader)
    {
        Index = index;
        _reader = reader;
        VibrateCommand = new AsyncRelayCommand(VibrateAsync, () => IsConnected);
    }

    public int Index { get; }

    public string Title => string.Create(CultureInfo.CurrentCulture, $"Controller {Index + 1}");

    public bool IsConnected => _state is not null;

    public string StatusText => IsConnected ? "Connected" : "Not connected";

    public IAsyncRelayCommand VibrateCommand { get; }

    public bool A => Pressed(GamepadButton.A);

    public bool B => Pressed(GamepadButton.B);

    public bool X => Pressed(GamepadButton.X);

    public bool Y => Pressed(GamepadButton.Y);

    public bool LB => Pressed(GamepadButton.LeftShoulder);

    public bool RB => Pressed(GamepadButton.RightShoulder);

    public bool Back => Pressed(GamepadButton.Back);

    public bool Start => Pressed(GamepadButton.Start);

    public bool LS => Pressed(GamepadButton.LeftThumb);

    public bool RS => Pressed(GamepadButton.RightThumb);

    public bool Up => Pressed(GamepadButton.DPadUp);

    public bool Down => Pressed(GamepadButton.DPadDown);

    public bool Left => Pressed(GamepadButton.DPadLeft);

    public bool Right => Pressed(GamepadButton.DPadRight);

    /// <summary>Canvas position of the left stick dot inside its circle.</summary>
    public double LeftDotX => StickRadius + ((_state?.LeftX ?? 0) * (StickRadius - DotRadius)) - DotRadius;

    public double LeftDotY => StickRadius - ((_state?.LeftY ?? 0) * (StickRadius - DotRadius)) - DotRadius;

    public double RightDotX => StickRadius + ((_state?.RightX ?? 0) * (StickRadius - DotRadius)) - DotRadius;

    public double RightDotY => StickRadius - ((_state?.RightY ?? 0) * (StickRadius - DotRadius)) - DotRadius;

    public double LeftTrigger => _state?.LeftTrigger ?? 0;

    public double RightTrigger => _state?.RightTrigger ?? 0;

    public string LeftStickText => StickText(_state?.LeftX, _state?.LeftY, _leftRest);

    public string RightStickText => StickText(_state?.RightX, _state?.RightY, _rightRest);

    public bool LeftDrift => IsConnected && _leftRest > 0.12;

    public bool RightDrift => IsConnected && _rightRest > 0.12;

    public string TriggerText => string.Create(CultureInfo.CurrentCulture, $"LT {LeftTrigger * 100:0}% · RT {RightTrigger * 100:0}%");

    internal void Update(GamepadState? state)
    {
        var wasConnected = IsConnected;
        if (state is not null && _state is not null && state.Packet == _state.Packet && wasConnected)
        {
            TrackRest(state);
            return; // nothing changed
        }

        _state = state;
        if (state is not null)
        {
            TrackRest(state);
        }
        else
        {
            _rest.Clear();
            _leftRest = _rightRest = 0;
        }

        OnPropertyChanged(string.Empty);
        if (wasConnected != IsConnected)
        {
            VibrateCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// The smallest stick offset over the last three seconds: with your thumbs off the sticks this is the resting
    /// position, so a value above about 12% means the stick drifts.
    /// </summary>
    private void TrackRest(GamepadState state)
    {
        var now = DateTime.UtcNow;
        _rest.Enqueue((now, GamepadState.Magnitude(state.LeftX, state.LeftY), GamepadState.Magnitude(state.RightX, state.RightY)));
        while (_rest.Count > 0 && now - _rest.Peek().At > TimeSpan.FromSeconds(3))
        {
            _rest.Dequeue();
        }

        var left = _rest.Min(r => r.Left);
        var right = _rest.Min(r => r.Right);
        if (Math.Abs(left - _leftRest) > 0.005 || Math.Abs(right - _rightRest) > 0.005)
        {
            _leftRest = left;
            _rightRest = right;
            OnPropertyChanged(nameof(LeftStickText));
            OnPropertyChanged(nameof(RightStickText));
            OnPropertyChanged(nameof(LeftDrift));
            OnPropertyChanged(nameof(RightDrift));
        }
    }

    private bool Pressed(GamepadButton button) => _state?.IsPressed(button) == true;

    private static string StickText(double? x, double? y, double rest)
        => x is null || y is null
            ? "—"
            : string.Create(CultureInfo.CurrentCulture, $"{GamepadState.Magnitude(x.Value, y.Value) * 100:0}% · at rest {rest * 100:0}%");

    private async Task VibrateAsync()
    {
        _reader.Vibrate(Index, 0.8, 0);
        await Task.Delay(350);
        _reader.Vibrate(Index, 0, 0.8);
        await Task.Delay(350);
        _reader.Vibrate(Index, 0, 0);
    }
}

/// <summary>Controller, mouse polling rate and keyboard tester. Nothing is changed on the PC.</summary>
public sealed class InputTestViewModel : ObservableObject
{
    private readonly IGamepadReader _reader;
    private readonly HashSet<string> _held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _released = new(StringComparer.Ordinal);
    private DispatcherTimer? _padTimer;
    private DispatcherTimer? _mouseTimer;
    private DateTime _lastDisconnectedPoll = DateTime.MinValue;
    private readonly Queue<int> _mouseWindows = new();
    private int _mouseHz;
    private int _mousePeakHz;
    private int _maxRollover;
    private int _chatter;

    public InputTestViewModel(IGamepadReader reader)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        for (var i = 0; i < 4; i++)
        {
            Controllers.Add(new ControllerViewModel(i, reader));
        }

        ResetKeyboardCommand = new RelayCommand(ResetKeyboard);
        ResetMouseCommand = new RelayCommand(() =>
        {
            _mousePeakHz = 0;
            _mouseHz = 0;
            _mouseWindows.Clear();
            OnPropertyChanged(nameof(MouseText));
            OnPropertyChanged(nameof(MousePeakText));
        });
    }

    public ObservableCollection<ControllerViewModel> Controllers { get; } = [];

    public bool AnyControllerConnected => Controllers.Any(c => c.IsConnected);

    /// <summary>Raw-input counter, started by the view while this tab is visible.</summary>
    public MousePollingMeter Meter { get; } = new();

    public string MouseText => _mouseHz == 0 ? "Move the mouse quickly in circles over the box" : string.Create(CultureInfo.CurrentCulture, $"{_mouseHz} Hz");

    public string MousePeakText => _mousePeakHz == 0 ? string.Empty : string.Create(CultureInfo.CurrentCulture, $"Highest: {_mousePeakHz} Hz · {MouseClass(_mousePeakHz)}");

    public IRelayCommand ResetMouseCommand { get; }

    public IRelayCommand ResetKeyboardCommand { get; }

    public ObservableCollection<string> RecentKeys { get; } = [];

    public string HeldText => _held.Count == 0 ? "Press keys…" : string.Join(" + ", _held);

    public string RolloverText => string.Create(CultureInfo.CurrentCulture, $"{_maxRollover} keys at once");

    public string ChatterText => _chatter == 0
        ? "No key chatter detected"
        : string.Create(CultureInfo.CurrentCulture, $"{Amount.Of(_chatter, "possible chatter event")}: a key registered twice within 30 ms. A worn switch can do this.");

    public void OnShown()
    {
        _padTimer ??= new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        _padTimer.Tick -= OnPadTick;
        _padTimer.Tick += OnPadTick;
        _padTimer.Start();
        _mouseTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _mouseTimer.Tick -= OnMouseTick;
        _mouseTimer.Tick += OnMouseTick;
        _mouseTimer.Start();
    }

    public void OnHidden()
    {
        _padTimer?.Stop();
        _mouseTimer?.Stop();
        Meter.Stop();
        foreach (var controller in Controllers.Where(c => c.IsConnected))
        {
            _reader.Vibrate(controller.Index, 0, 0);
        }
    }

    private void OnPadTick(object? sender, EventArgs e)
    {
        // Polling an empty XInput slot is slow, so empty slots are checked every two seconds only.
        var pollEmpty = DateTime.UtcNow - _lastDisconnectedPoll > TimeSpan.FromSeconds(2);
        if (pollEmpty)
        {
            _lastDisconnectedPoll = DateTime.UtcNow;
        }

        var before = AnyControllerConnected;
        foreach (var controller in Controllers)
        {
            if (controller.IsConnected || pollEmpty)
            {
                controller.Update(_reader.Read(controller.Index));
            }
        }

        if (before != AnyControllerConnected)
        {
            OnPropertyChanged(nameof(AnyControllerConnected));
        }
    }

    private void OnMouseTick(object? sender, EventArgs e)
    {
        var count = Meter.TakeCount();
        _mouseWindows.Enqueue(count);
        while (_mouseWindows.Count > 4)
        {
            _mouseWindows.Dequeue();
        }

        // Reports per second over the last second; only while the mouse is clearly moving.
        var perSecond = _mouseWindows.Sum();
        if (_mouseWindows.Count == 4 && _mouseWindows.All(c => c > 5))
        {
            _mouseHz = perSecond;
            _mousePeakHz = Math.Max(_mousePeakHz, perSecond);
            OnPropertyChanged(nameof(MouseText));
            OnPropertyChanged(nameof(MousePeakText));
        }
    }

    internal static string MouseClass(int hz) => hz switch
    {
        >= 6000 => "8000 Hz class",
        >= 3000 => "4000 Hz class",
        >= 1500 => "2000 Hz class",
        >= 700 => "1000 Hz (gaming mouse)",
        >= 350 => "500 Hz",
        _ => "125 Hz (office mouse, or the mouse is not moving fast enough)",
    };

    /// <summary>Called by the view's key events.</summary>
    public void KeyDown(string key, bool isRepeat)
    {
        if (isRepeat || !_held.Add(key))
        {
            return;
        }

        if (_released.TryGetValue(key, out var released) && DateTime.UtcNow - released < TimeSpan.FromMilliseconds(30))
        {
            _chatter++;
            OnPropertyChanged(nameof(ChatterText));
        }

        _maxRollover = Math.Max(_maxRollover, _held.Count);
        RecentKeys.Insert(0, key);
        while (RecentKeys.Count > 14)
        {
            RecentKeys.RemoveAt(RecentKeys.Count - 1);
        }

        OnPropertyChanged(nameof(HeldText));
        OnPropertyChanged(nameof(RolloverText));
    }

    public void KeyUp(string key)
    {
        if (_held.Remove(key))
        {
            _released[key] = DateTime.UtcNow;
            OnPropertyChanged(nameof(HeldText));
        }
    }

    /// <summary>Clears held keys when the box loses focus (key-up events are not delivered then).</summary>
    public void ReleaseAll()
    {
        _held.Clear();
        OnPropertyChanged(nameof(HeldText));
    }

    private void ResetKeyboard()
    {
        _held.Clear();
        _released.Clear();
        _maxRollover = 0;
        _chatter = 0;
        RecentKeys.Clear();
        OnPropertyChanged(nameof(HeldText));
        OnPropertyChanged(nameof(RolloverText));
        OnPropertyChanged(nameof(ChatterText));
    }
}
