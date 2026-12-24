using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.App.Views;
using avgstef.Core.BlindTest;
using avgstef.Core.Performance;
using avgstef.Modules.Gaming;
using avgstef.Resources.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace avgstef.App.Demo;

/// <summary>
/// Films the videos of the guide. What happens in each one stands in a text file in marketing/guide, one step per line, so
/// that the pictures fit the spoken text. A step that does not work is written down, and the next one goes on.
/// </summary>
internal sealed partial class ShowcaseTour
{
    private readonly List<string> _problems = [];
    private readonly List<object> _beats = [];
    private readonly List<object> _looks = [];
    private (string Name, int Start, double Seconds, bool IsLive)? _beat;

    /// <summary>A quick run that only takes one picture at the end of every sentence.</summary>
    private bool IsDraft { get; } = Environment.GetEnvironmentVariable("AVGSTEF_GUIDE_DRAFT") == "1";

    private double Now => _cursor.Count / (double)Rate;

    private async Task GuideAsync(string script)
    {
        foreach (var line in await File.ReadAllLinesAsync(script))
        {
            var step = line.Trim();
            if (step.Length == 0 || step[0] == '#')
            {
                continue;
            }

            try
            {
                var space = step.IndexOf(' ', StringComparison.Ordinal);
                await StepAsync(space < 0 ? step : step[..space], space < 0 ? string.Empty : step[(space + 1)..].Trim());
            }
            catch (Exception ex)
            {
                _problems.Add($"{_beat?.Name}: {step}: {ex.Message.Split('\n')[0]}");
            }
        }

        await EndBeatAsync();
        await EndAsync();
        await File.WriteAllLinesAsync(Path.Combine(folder, _name + ".problems.txt"), _problems);
    }

    private async Task StepAsync(string step, string text)
    {
        switch (step)
        {
            case "slower": break;
            case "open": await OpenAsync(text, 1500); break;
            case "pause": await Task.Delay((int)(Number(text) * 1000)); break;
            case "do": await SetUpAsync(text); break;
            case "begin":
                // A click on the empty title bar, so that the keyboard belongs to this window.
                SetCursorPos(620, 24);
                MouseEvent(0x0002, 0, 0, 0, UIntPtr.Zero);
                MouseEvent(0x0004, 0, 0, 0, UIntPtr.Zero);
                await Task.Delay(300);
                var start = Numbers(text);
                await BeginAsync(Path.GetFileNameWithoutExtension(_script), new Point(start[0], start[1]));
                window.Activate();
                break;
            case "beat":
                // beat name seconds [live]: a sentence that takes that long to say
                var parts = text.Split(' ');
                await EndBeatAsync();
                _beat = (parts[0], _cursor.Count, Number(parts[1]), parts.Contains("live"));
                break;
            case "at": await HoldAsync((_beat!.Value.Start / (double)Rate) + (Number(text) * _beat.Value.Seconds) - Now); break;
            case "hold": await HoldAsync(Number(text)); break;
            case "click": await PressOnAsync(() => Spot(text)); break;
            case "clickat": var there = Numbers(text); await PressOnAsync(() => new Point(there[0], there[1])); break;
            case "move": await MoveAsync(() => Spot(text), 0.6); break;
            case "moveto": var to = Numbers(text); await MoveAsync(() => new Point(to[0], to[1]), 0.6); break;
            case "show": await ScrollToAsync(text); break;
            case "wheel": await WheelAsync((int)Number(text)); break;
            case "slide": await SlideAsync(text); break;
            case "bend": await BendAsync(Numbers(text)); break;
            case "keys": await KeysAsync([.. text.Split(' ').Select(KeyOf)]); break;
            case "type": await TypeAsync(text); break;
            case "chord": await ChordAsync([.. text.Split(' ').Select(KeyOf)]); break;
            case "card": var card = Numbers(text); Film.Card = Reading(card[0], card[1]); break;
            case "look": Look("look", text); break;
            case "mark": Look("mark", text); break;
            default: throw new InvalidOperationException("Unknown step");
        }
    }

    private async Task EndBeatAsync()
    {
        if (_beat is not { } beat)
        {
            return;
        }

        var said = (beat.Start / (double)Rate) + beat.Seconds;
        await HoldAsync(beat.IsLive ? Math.Max(0.4, said - Now) : Math.Min(0.5, Math.Max(0.3, said - Now)));
        _beats.Add(new { name = beat.Name, start = beat.Start, end = _cursor.Count });
        if (IsDraft)
        {
            Draw(_picture!);
            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(_picture));
            await using var file = File.Create(Path.Combine(folder, $"{_name} {beat.Name}.jpg"));
            encoder.Save(file);
        }

        _beat = null;
    }

    /// <summary>Where the picture should go close: a part of the page, a rectangle or everything.</summary>
    private void Look(string kind, string text)
    {
        double[] place;
        if (text == "full")
        {
            place = [0, 0, window.ActualWidth, window.ActualHeight];
        }
        else if (text[0] == '@')
        {
            place = Numbers(text[1..]);
        }
        else
        {
            var element = Seek(text);
            var at = OnWindow(element, new Point());
            place = [Math.Round(at.X), Math.Round(at.Y), Math.Round(element.ActualWidth), Math.Round(element.ActualHeight)];
        }

        _looks.Add(new { kind, at = Now, place });
    }

    // ------------------------------------------------------------------ Hands

    private async Task PressOnAsync(Func<Point> to)
    {
        await MoveAsync(to, 0.6);
        await HoldAsync(0.1);
        await PressAsync(true);
        await HoldAsync(0.07);
        await PressAsync(false);
    }

    /// <summary>Where a person would point: at the switch at the end of a long line, or at the box at its start.</summary>
    private Point Spot(string text)
    {
        var element = Seek(text);
        return element is not ToggleButton { ActualWidth: > 120, ActualHeight: < 70 } or RadioButton ? Middle(element)
            : text.StartsWith("tick:", StringComparison.Ordinal) ? OnWindow(element, new Point(12, element.ActualHeight / 2))
            : OnWindow(element, new Point(element.ActualWidth - 22, element.ActualHeight / 2));
    }

    private async Task ScrollToAsync(string text)
    {
        // The wheel only turns the page when the mouse is over it.
        if (_pointer.Y < 260 || _pointer.X < 270)
        {
            await MoveAsync(() => new Point(760, 440), 0.45);
        }

        var before = double.NaN;
        for (var i = 0; i < 40; i++)
        {
            // Where it should be, or where the page ends.
            var y = Middle(Seek(text)).Y;
            if (y is > 150 and < 660 || Math.Abs(y - before) < 1)
            {
                break;
            }

            before = y;
            await WheelAsync(y > 400 ? -2 : 2);
        }

        await HoldAsync(0.45);
    }

    private async Task WheelAsync(int notches)
    {
        for (var i = 0; i < Math.Abs(notches); i++)
        {
            MouseEvent(0x0800, 0, 0, unchecked((uint)(Math.Sign(notches) * 120)), UIntPtr.Zero);
            await HoldAsync(0.09);
        }

        await HoldAsync(0.16);
    }

    /// <summary>slide name=value</summary>
    private async Task SlideAsync(string text)
    {
        var parts = text.Split('=');
        var slider = Find<Slider>(window).First(s => s.IsVisible && AutomationProperties.GetName(s) == parts[0]);
        Point Thumb(double value) => OnWindow(slider, new Point(8 + ((slider.ActualWidth - 16) * (value - slider.Minimum) / Math.Max(1, slider.Maximum - slider.Minimum)), slider.ActualHeight / 2));
        await MoveAsync(() => Thumb(slider.Value), 0.55);
        await HoldAsync(0.08);
        await PressAsync(true);
        await GlideAsync(_pointer, Thumb(Number(parts[1])), 0.8);
        await HoldAsync(0.1);
        await PressAsync(false);
    }

    /// <summary>bend point x y: drags a point of the fan curve.</summary>
    private async Task BendAsync(double[] numbers)
    {
        var editor = Find<FanCurveEditor>(window).First(e => e.IsVisible);
        var point = services.GetRequiredService<PerformanceViewModel>().Fan.Curve[(int)numbers[0]];
        await MoveAsync(() => OnWindow(editor, editor.PlaceOf(point)), 0.55);
        await PressAsync(true);
        await GlideAsync(_pointer, new Point(_pointer.X + numbers[1], _pointer.Y + numbers[2]), 0.9);
        await HoldAsync(0.15);
        await PressAsync(false);
    }

    private async Task TypeAsync(string text)
    {
        foreach (var letter in text)
        {
            await KeysAsync(letter == ' ' ? (byte)0x20 : (byte)char.ToUpperInvariant(letter));
            await HoldAsync(0.09);
        }
    }

    /// <summary>Several keys held at the same time, long enough to be seen.</summary>
    private async Task ChordAsync(byte[] keys)
    {
        foreach (var key in keys)
        {
            KeyEvent(key, 0, 0, UIntPtr.Zero);
            await HoldAsync(0.12);
        }

        await HoldAsync(0.9);
        foreach (var key in keys)
        {
            KeyEvent(key, 0, 2, UIntPtr.Zero);
        }
    }

    private static byte KeyOf(string name) => name.ToLowerInvariant() switch
    {
        "ctrl" => 0x11,
        "alt" => 0x12,
        "esc" => 0x1B,
        "enter" => 0x0D,
        "space" => 0x20,
        "back" => 0x08,
        _ => (byte)char.ToUpperInvariant(name[0]),
    };

    // ------------------------------------------------------------------ What happens before the camera runs

    private async Task SetUpAsync(string what)
    {
        var space = what.IndexOf(' ', StringComparison.Ordinal);
        var (name, text) = space < 0 ? (what, string.Empty) : (what[..space], what[(space + 1)..]);
        switch (name)
        {
            case "curve":
                services.GetRequiredService<PerformanceViewModel>().CurveCommand.Execute(text);
                break;
            case "speedtest":
                await MeasureAsync(text);
                break;
            case "blind":
                await GuessAsync(int.Parse(text, CultureInfo.InvariantCulture));
                break;
            case "circle":
                // The mouse really moves here, as fast as Windows lets it, and the page counts it.
                var middle = Middle(Seek(text));
                SetCursorPos((int)middle.X, (int)middle.Y + 60);
                for (var i = 0; i < 400; i++)
                {
                    for (var step = 0; step < 16; step++)
                    {
                        MouseEvent(0x0001, (int)Math.Round(4 * Math.Cos(i / 8.0)), (int)Math.Round(4 * Math.Sin(i / 8.0)), 0, UIntPtr.Zero);
                    }

                    await Task.Delay(1);
                }

                break;
            case "largefolder":
                services.GetRequiredService<MaintenanceViewModel>().ChooseFolderCommand.Execute(null);
                break;
            default:
                throw new InvalidOperationException("Unknown preparation");
        }

        await Task.Delay(700);
    }

    /// <summary>A whole run of the FPS test, with the time in the film passing quickly.</summary>
    private async Task MeasureAsync(string label)
    {
        var test = services.GetRequiredService<FrameTestService>();
        var frames = services.GetRequiredService<FrameService>();
        var store = services.GetRequiredService<FrameRunStore>();
        async Task PassAsync()
        {
            Film.Now = Film.Now.AddSeconds(0.5);
            await frames.PumpAsync();
        }

        for (var i = 0; i < 12; i++)
        {
            await PassAsync();
        }

        (services.GetRequiredService<ISystemTrace>() as DemoTrace)?.Rewind(label.StartsWith("Before", StringComparison.Ordinal) ? 7 : 20);
        test.Seconds = 30;
        test.Start();
        for (var i = 0; i < 200 && test.Phase != FrameTestPhase.Idle; i++)
        {
            await PassAsync();
        }

        store.Update(s => s.Runs[0].Label = label);
    }

    /// <summary>Plays rounds of the blind test that runs inside avgstef.</summary>
    private async Task GuessAsync(int rounds)
    {
        var page = services.GetRequiredService<BlindTestViewModel>();
        if (page.IsReady)
        {
            page.SelectCommand.Execute(page.Options.Last(o => o.Definition.RunsInsideApp));
            await page.StartCommand.ExecuteAsync(null);
        }

        var service = services.GetRequiredService<BlindTestService>();
        for (var i = 0; i < rounds; i++)
        {
            while (service.Phase == BlindPhase.Switching)
            {
                await Task.Delay(50);
            }

            await service.GuessAsync(i % 6 == 4 ? BlindChoice.B : service.Run!.CurrentSetup);
        }
    }

    // ------------------------------------------------------------------ Finding things on the page

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static double[] Numbers(string text) => [.. text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(Number)];

    /// <summary>
    /// kind:name finds one thing the way a person would describe it. "button:Check now", "tab:Fans", "text:Quick settings",
    /// "box:Quick settings" (the card around that text), "switch:Overlay", "name:Refresh rate" (what a screen reader says).
    /// A number after a hash picks one of several: "button:Put back#2".
    /// </summary>
    private FrameworkElement Seek(string text)
    {
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var kind = colon < 0 ? text : text[..colon];
        var name = colon < 0 ? string.Empty : text[(colon + 1)..];
        var number = 1;
        var hash = name.LastIndexOf('#');
        if (hash > 0 && int.TryParse(name[(hash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var chosen))
        {
            (number, name) = (chosen, name[..hash]);
        }

        IEnumerable<FrameworkElement> all = kind switch
        {
            "rail" => [Rail(name)],
            "tab" => [TabOf(name)],
            "segment" => [Segment(name)],
            "profile" => [Profile(name)],
            "tile" => [Tile(name)],
            "button" => All<ButtonBase>().Where(b => Says(b, name)),
            "text" => All<TextBlock>().Where(t => t.Text == name || t.Text.StartsWith(name, StringComparison.Ordinal)),
            "box" => All<TextBlock>().Where(t => t.Text == name).Select(Box),
            "row" => All<TextBlock>().Where(t => t.Text == name).Select(t => (FrameworkElement)VisualTreeHelper.GetParent(t)),
            "switch" => All<TextBlock>().Where(t => t.Text == name).Select(Switch),
            "tick" => All<CheckBox>().Where(c => AutomationProperties.GetName(c) == name),
            "name" => All<FrameworkElement>().Where(c => AutomationProperties.GetName(c) == name),
            "option" => Find<Popup>(window).Where(p => p is { IsOpen: true, Child: not null }).SelectMany(p => Find<ListBoxItem>(p.Child)).Where(i => Find<TextBlock>(i).Any(t => t.Text == name)),
            "curve" => All<FanCurveEditor>(),
            "confirm" => All<Button>().Where(b => b.DataContext is ConfirmationService && b.Command == services.GetRequiredService<ConfirmationService>().ConfirmCommand),
            "cancel" => All<Button>().Where(b => b.DataContext is ConfirmationService && b.Command == services.GetRequiredService<ConfirmationService>().CancelCommand),
            "play" => All<Button>().Where(b => b.Command == services.GetRequiredService<HomeViewModel>().PlayCommand),
            "change" => All<Button>().Where(b => Equals(b.Content, "Put back") && b.DataContext is ChangeItem item && item.Name == name),
            _ => throw new InvalidOperationException("Unknown kind of thing"),
        };
        return all.Skip(number - 1).FirstOrDefault() ?? throw new InvalidOperationException($"not on the page. Buttons there: {string.Join(", ", All<ButtonBase>().Select(NameOf).Where(n => n.Length > 0).Distinct().Take(40))}");
    }

    private IEnumerable<T> All<T>()
        where T : FrameworkElement => Find<T>(window).Where(e => e.IsVisible && e.ActualWidth > 0);

    private static bool Says(ButtonBase button, string name) => NameOf(button) == name || AutomationProperties.GetName(button) == name || Find<TextBlock>(button).Any(t => t.Text == name);

    private static string NameOf(ButtonBase button) => button.Content as string ?? (AutomationProperties.GetName(button) is { Length: > 0 } name ? name : Find<TextBlock>(button).FirstOrDefault()?.Text ?? string.Empty);

    /// <summary>The nearest card around something.</summary>
    private static FrameworkElement Box(DependencyObject inside)
    {
        for (var at = VisualTreeHelper.GetParent(inside); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is Border { Background: not null, ActualWidth: > 180, ActualHeight: > 60 } border && border.CornerRadius.TopLeft > 4)
            {
                return border;
            }
        }

        throw new InvalidOperationException("no card around it");
    }

    private static FrameworkElement Switch(DependencyObject label)
    {
        for (var at = VisualTreeHelper.GetParent(label); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (Find<ToggleButton>(at).FirstOrDefault(t => t.IsVisible && t is not RadioButton) is { } found)
            {
                return found;
            }
        }

        throw new InvalidOperationException("no switch beside it");
    }
}
