using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace avgstef.App.Hud;

/// <summary>System-wide shortcuts that also work inside a game, through Windows' own RegisterHotKey.</summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint NoRepeat = 0x4000;
    private static readonly IntPtr MessageOnlyParent = new(-3);

    private readonly Dictionary<int, Action> _actions = [];
    private HwndSource? _source;
    private int _nextId = 1;

    /// <summary>Registers a shortcut. Returns null when another program already uses it.</summary>
    public IDisposable? Register(ModifierKeys modifiers, Key key, Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_source is null)
        {
            _source = new HwndSource(new HwndSourceParameters("avgstef hotkeys") { ParentWindow = MessageOnlyParent, WindowStyle = 0 });
            _source.AddHook(Hook);
        }

        var id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, (uint)modifiers | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key)))
        {
            return null;
        }

        _actions[id] = action;
        return new Registration(this, id);
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys.ToList())
        {
            Unregister(id);
        }

        _source?.Dispose();
        _source = null;
    }

    private void Unregister(int id)
    {
        if (_actions.Remove(id) && _source is not null)
        {
            UnregisterHotKey(_source.Handle, id);
        }
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }

        return IntPtr.Zero;
    }

    private sealed class Registration(HotkeyService owner, int id) : IDisposable
    {
        public void Dispose() => owner.Unregister(id);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
