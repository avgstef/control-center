using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using avgstef.Core.BlindTest;
using avgstef.Core.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Hud;

public enum BlindPhase
{
    Ready,
    Switching,
    Playing,
    Finished,
}

/// <summary>
/// Runs a blind test: hides every screen, switches the refresh rate, shows the screens again and waits for a guess.
/// Refresh rates are changed for now only, and the one you had is put back when the test ends, stops or fails.
/// </summary>
public sealed class BlindTestService : IDisposable
{
    private static readonly TimeSpan DarkTime = TimeSpan.FromMilliseconds(3200);
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(700);

    private readonly IDisplayService _displays;
    private readonly HotkeyService _hotkeys;
    private readonly ILogger<BlindTestService> _logger;
    private readonly List<IDisposable> _keys = [];
    private readonly List<Window> _curtains = [];
    private Window? _prompt;
    private DisplayInfo? _display;
    private int _currentRate;

    public BlindTestService(IDisplayService displays, HotkeyService hotkeys, ILogger<BlindTestService> logger)
    {
        _displays = displays ?? throw new ArgumentNullException(nameof(displays));
        _hotkeys = hotkeys ?? throw new ArgumentNullException(nameof(hotkeys));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler? Changed;

    public BlindPhase Phase { get; private set; }

    public BlindTestRun? Run { get; private set; }

    /// <summary>Why the last test stopped early, in plain words.</summary>
    public string? Problem { get; private set; }

    public DisplayInfo? PrimaryDisplay() => _displays.List() is { Count: > 0 } all ? all.FirstOrDefault(d => d.IsPrimary) ?? all[0] : null;

    public async Task StartAsync(BlindTestDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (Phase is BlindPhase.Switching or BlindPhase.Playing)
        {
            return;
        }

        Problem = null;
        Run = BlindTestRun.Create(definition, Random.Shared);
        if (!definition.RunsInsideApp)
        {
            _display = PrimaryDisplay();
            if (_display is null)
            {
                Stop("Windows did not report a display.");
                return;
            }

            _currentRate = _display.CurrentRefreshRate;
        }

        Listen(Key.F9, () => _ = GuessAsync(BlindChoice.A));
        Listen(Key.F10, () => _ = GuessAsync(BlindChoice.B));
        Listen(Key.F8, () => Stop(null));
        await NextRoundAsync();
    }

    public async Task GuessAsync(BlindChoice guess)
    {
        if (Phase != BlindPhase.Playing || Run is null)
        {
            return;
        }

        Run.Guess(guess);
        if (Run.IsComplete)
        {
            CloseTools();
            RestoreDisplay();
            SetPhase(BlindPhase.Finished);
            return;
        }

        await NextRoundAsync();
    }

    /// <summary>Ends the test without a result and puts the refresh rate back.</summary>
    public void Stop(string? problem)
    {
        Problem = problem;
        CloseTools();
        RestoreDisplay();
        SetPhase(BlindPhase.Ready);
    }

    public void Dispose()
    {
        CloseTools();
        RestoreDisplay();
    }

    private async Task NextRoundAsync()
    {
        var run = Run!;
        _prompt?.Close();
        _prompt = null;
        SetPhase(BlindPhase.Switching);
        if (run.Definition.RunsInsideApp)
        {
            await Task.Delay(900);
        }
        else
        {
            DrawCurtains($"Round {run.CurrentRound} of {run.TotalRounds}");
            var dark = Task.Delay(DarkTime);
            await Task.Delay(300);
            var target = (run.CurrentSetup == BlindChoice.A ? run.Definition.RateA : run.Definition.RateB)!.Value;
            if (_display is not { } display)
            {
                return; // stopped before the switch began
            }

            foreach (var rate in BlindTestPlanner.SwitchSteps(_currentRate, target, display.AvailableRefreshRates))
            {
                if (Run != run || Phase != BlindPhase.Switching)
                {
                    return; // stopped: the normal rate is already back and must not be changed again
                }

                var result = _displays.SetTemporaryRefreshRate(display.DeviceName, rate);
                if (!result.Succeeded)
                {
                    _logger.LogWarning("Blind test stopped: {Message}", result.Message);
                    Stop(result.Message);
                    return;
                }

                _currentRate = rate;
                await Task.Delay(SettleTime);
            }

            await dark;
        }

        if (Run != run || Phase != BlindPhase.Switching)
        {
            return; // stopped while the screens were dark
        }

        OpenCurtains();
        if (!run.Definition.RunsInsideApp)
        {
            ShowPrompt(run);
        }

        SetPhase(BlindPhase.Playing);
    }

    private void RestoreDisplay()
    {
        if (_display is { } display)
        {
            _display = null;
            if (_currentRate != display.CurrentRefreshRate)
            {
                var result = _displays.SetTemporaryRefreshRate(display.DeviceName, display.CurrentRefreshRate);
                _logger.LogInformation("Blind test over, back to {Rate} Hz: {Message}", display.CurrentRefreshRate, result.Message);
            }
        }
    }

    private void Listen(Key key, Action action)
    {
        if (_hotkeys.Register(ModifierKeys.None, key, action) is { } registration)
        {
            _keys.Add(registration);
        }
        else
        {
            _logger.LogInformation("{Key} is used by another program; the buttons still work", key);
        }
    }

    private void CloseTools()
    {
        _keys.ForEach(k => k.Dispose());
        _keys.Clear();
        _prompt?.Close();
        _prompt = null;
        OpenCurtains();
    }

    /// <summary>Covers the whole desktop in black. The cover is the same every round, so it gives no hint.</summary>
    private void DrawCurtains(string text)
    {
        OpenCurtains();
        var curtain = new Window
        {
            Title = "avgstef",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Background = Brushes.Black,
            Left = SystemParameters.VirtualScreenLeft,
            Top = SystemParameters.VirtualScreenTop,
            Width = SystemParameters.VirtualScreenWidth,
            Height = SystemParameters.VirtualScreenHeight,
        };
        var label = new TextBlock
        {
            Text = text,
            FontSize = 30,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0x64, 0x73)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-SystemParameters.VirtualScreenLeft + 60, -SystemParameters.VirtualScreenTop + 48, 0, 0),
        };
        label.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Display");
        curtain.Content = label;
        HudWindows.MakeClickThrough(curtain);
        curtain.Show();
        HudWindows.BringToTop(curtain);
        _curtains.Add(curtain);
    }

    private void OpenCurtains()
    {
        foreach (var curtain in _curtains)
        {
            curtain.Close();
        }

        _curtains.Clear();
    }

    private void ShowPrompt(BlindTestRun run)
    {
        _prompt = HudWindows.Create(new Views.BlindPrompt { DataContext = run, Margin = new Thickness(20) }, topmost: true);
        HudWindows.MakeClickThrough(_prompt);
        _prompt.SizeChanged += (s, _) =>
        {
            var window = (Window)s;
            window.Left = (SystemParameters.PrimaryScreenWidth - window.ActualWidth) / 2;
            window.Top = 4;
        };
        _prompt.Show();
        HudWindows.BringToTop(_prompt);
        _prompt.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
    }

    private void SetPhase(BlindPhase phase)
    {
        Phase = phase;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
