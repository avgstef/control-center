using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.App.Views;
using avgstef.Core.Hud;
using avgstef.Core.Modules;
using avgstef.Core.Performance;
using avgstef.Modules.Gaming;
using avgstef.Resources.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace avgstef.App.Demo;

/// <summary>
/// What the demo hardware reports while avgstef films itself ("avgstef.exe --film folder"). Time stands still between two
/// pictures, so the recording is smooth on any PC. Without the switch none of this is used.
/// </summary>
internal static class Film
{
    public static bool IsOn { get; set; }

    /// <summary>The time in the film.</summary>
    public static DateTimeOffset Now { get; set; } = new(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);

    public static GraphicsReading? Card { get; set; }

    /// <summary>Progress of the pretend graphics card test, 0…1.</summary>
    public static double Stress { get; set; }
}

internal sealed class FilmTime : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => Film.Now;
}

/// <summary>Records avgstef's own pages picture by picture at twice the normal size, for its videos.</summary>
public sealed class FilmTour(string folder, MainWindow window, IServiceProvider services)
{
    public const string Argument = "--film";

    private const int Rate = 30;
    private const int Scale = 2;

    private readonly Dictionary<string, object> _report = [];
    private readonly List<double[]> _cursor = [];
    private readonly Dictionary<string, double[]> _marks = [];
    private RenderTargetBitmap? _picture;
    private byte[] _pixels = [];
    private Process? _encoder;
    private string _name = string.Empty;
    private Point _pointer = new(900, 700);
    private bool _down;

    public static string? FolderFrom(string[] args)
    {
        var at = Array.FindIndex(args, a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));
        return at < 0 || at + 1 >= args.Length ? null : Directory.CreateDirectory(Path.GetFullPath(args[at + 1])).FullName;
    }

    public async Task RunAsync()
    {
        try
        {
            window.WindowState = WindowState.Normal;
            (window.MaxWidth, window.Left, window.Top, window.Width, window.Height) = (1440, 0, 0, 1440, 900);
            await Task.Delay(3000);
            MotionSettings.AnimationsEnabled = false;
            var shell = services.GetRequiredService<ShellViewModel>();
            var only = Environment.GetEnvironmentVariable("AVGSTEF_FILM") ?? string.Empty;
            bool Wanted(string scene) => only.Length == 0 || only.Contains(scene, StringComparison.Ordinal);
            if (Wanted("tune"))
            {
                await TuneAsync(shell);
            }

            if (Wanted("fpstest"))
            {
                await FrameTestAsync(shell);
            }

            if (Wanted("performance"))
            {
                await PerformanceAsync(shell);
            }

            if (Wanted("network"))
            {
                await NetworkAsync(shell);
            }

            if (Wanted("overlay"))
            {
                await OverlayAsync();
            }
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "error.txt"), ex.ToString());
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "film.json"), JsonSerializer.Serialize(_report));
    }

    private async Task TuneAsync(ShellViewModel shell)
    {
        shell.NavigateCommand.Execute(ModuleIds.Tune);
        await Task.Delay(9000);
        var list = Find<ListBox>(window).First(l => l.IsVisible && l.ActualHeight > 300);
        var viewer = Find<ScrollViewer>(list).First();
        Begin("tune");
        Mark("list", list);
        _pointer = Center(list);
        for (var i = 0; i < 100; i++)
        {
            viewer.ScrollToVerticalOffset(Ease(i / 95.0) * Math.Min(1500, viewer.ScrollableHeight));
            await FrameAsync();
        }

        await EndAsync();
    }

    private async Task FrameTestAsync(ShellViewModel shell)
    {
        var test = services.GetRequiredService<FrameTestService>();
        var frames = services.GetRequiredService<FrameService>();
        shell.NavigateCommand.Execute(ModuleIds.FrameTest);
        await Task.Delay(1500);
        async Task PassAsync(double seconds)
        {
            Film.Now = Film.Now.AddSeconds(seconds);
            await frames.PumpAsync();
        }

        test.Seconds = 30;
        for (var i = 0; i < 12; i++)
        {
            await PassAsync(0.5);
        }

        // The run before the change, without a camera.
        var trace = services.GetRequiredService<ISystemTrace>() as DemoTrace;
        trace?.Rewind(7);
        test.Start();
        for (var i = 0; i < 200 && test.Phase != FrameTestPhase.Idle; i++)
        {
            await PassAsync(0.5);
        }

        services.GetRequiredService<FrameRunStore>().Update(s => s.Runs[0].Label = "Before the tweaks");
        Begin("fpstest");
        var start = Find<Button>(window).First(b => b.IsVisible && Equals(b.Content, "Start test"));
        Mark("start", start);
        _pointer = new Point(760, 640);
        for (var i = 0; i < 26; i++)
        {
            Move(new Point(760, 640), Center(start), i / 20.0);
            await PassAsync(1.0 / Rate);
            await FrameAsync();
        }

        _down = true;
        await FrameAsync();
        trace?.Rewind(20);
        test.Start();
        for (var i = 0; i < 4; i++)
        {
            _down = i < 2;
            await PassAsync(1.0 / Rate);
            await FrameAsync();
        }

        for (var i = 0; i < 160 && test.Phase != FrameTestPhase.Idle; i++)
        {
            await PassAsync(0.36);
            await FrameAsync();
        }

        services.GetRequiredService<FrameRunStore>().Update(s => s.Runs[0].Label = "After the tweaks");
        for (var i = 0; i < 80; i++)
        {
            Move(Center(start), new Point(470, 660), i / 30.0);
            await PassAsync(1.0 / Rate);
            await FrameAsync();
        }

        foreach (var graph in Find<FrameGraph>(window).Where(g => g.IsVisible))
        {
            Mark("graph", graph);
            Mark("result", Up<Border>(graph));
        }

        await EndAsync();
    }

    private async Task PerformanceAsync(ShellViewModel shell)
    {
        var service = services.GetRequiredService<PerformanceService>();
        var store = services.GetRequiredService<PerformanceConfigStore>();
        var page = services.GetRequiredService<PerformanceViewModel>();
        Film.Card = Reading(74, 97, 52, 212, 1905);
        shell.NavigateCommand.Execute(ModuleIds.Performance);
        await Task.Delay(2500);
        page.AddProfileCommand.Execute(null);
        store.Update(c => c.Current.Name = "Evening");
        page.Tab = 1;
        page.CurveCommand.Execute("Balanced");
        await Task.Delay(800);
        async Task ShowAsync(GraphicsReading card)
        {
            Film.Card = card;
            await service.PumpAsync();
        }

        // Fan curve
        var editor = Find<FanCurveEditor>(window).First();
        Begin("fans");
        Mark("editor", editor);
        Mark("card", Up<Border>(editor));
        Mark("live", Up<Border>(Find<RingGauge>(window).First(g => g.IsVisible)));
        var from = page.Fan.Curve[3];
        var second = page.Fan.Curve[1];
        for (var i = 0; i < 128; i++)
        {
            var warm = 77 - (12 * Ease((i - 24) / 80.0));
            await ShowAsync(Reading(warm, 97, 60 + (17 * Ease((i - 20) / 44.0)), 212, 1905 + (15 * Ease((i - 40) / 60.0))));
            if (i < 16)
            {
                Move(new Point(700, 640), On(editor, editor.PlaceOf(from)), i / 14.0);
            }
            else if (i < 62)
            {
                _down = true;
                var t = Ease((i - 18) / 40.0);
                page.Fan.Move(3, from.Temperature - (2 * t), from.Speed + (12 * t));
                editor.Held = 3;
                _pointer = On(editor, editor.PlaceOf(page.Fan.Curve[3]));
            }
            else if (i < 74)
            {
                _down = false;
                editor.Held = -1;
                Move(On(editor, editor.PlaceOf(page.Fan.Curve[3])), On(editor, editor.PlaceOf(page.Fan.Curve[1])), (i - 62) / 11.0);
            }
            else if (i < 106)
            {
                _down = true;
                var t = Ease((i - 76) / 26.0);
                page.Fan.Move(1, second.Temperature + (3 * t), second.Speed - (6 * t));
                editor.Held = 1;
                _pointer = On(editor, editor.PlaceOf(page.Fan.Curve[1]));
            }
            else
            {
                _down = false;
                editor.Held = -1;
            }

            await FrameAsync();
        }

        await EndAsync();

        // Clocks and their test
        page.Tab = 0;
        await Task.Delay(500);
        var core = Find<Slider>(window).First(s => AutomationProperties.GetName(s) == "Core clock offset");
        var memory = Find<Slider>(window).First(s => AutomationProperties.GetName(s) == "Memory clock offset");
        Begin("clocks");
        Mark("card", Up<Border>(core));
        for (var i = 0; i < 84; i++)
        {
            await ShowAsync(Reading(66, 97, 71, 212, 1920));
            if (i < 14)
            {
                Move(new Point(800, 560), Thumb(core), i / 12.0);
            }
            else if (i < 44)
            {
                _down = true;
                page.CoreOffset = (int)Math.Round(120 * Ease((i - 15) / 26.0) / 5) * 5;
                _pointer = Thumb(core);
            }
            else if (i < 53)
            {
                _down = false;
                Move(Thumb(core), Thumb(memory), (i - 44) / 8.0);
            }
            else if (i < 78)
            {
                _down = true;
                page.MemoryOffset = (int)Math.Round(500 * Ease((i - 54) / 22.0) / 10) * 10;
                _pointer = Thumb(memory);
            }
            else
            {
                _down = false;
            }

            await FrameAsync();
        }

        var keep = Find<Button>(window).First(b => b.IsVisible && Equals(b.Content, "Test and keep"));
        for (var i = 0; i < 15; i++)
        {
            Move(Thumb(memory), Center(keep), i / 12.0);
            _down = i > 12;
            await FrameAsync();
        }

        Film.Stress = 0;
        var apply = page.ApplyCommand.ExecuteAsync(null);
        _down = false;
        await Task.Delay(700);
        var confirm = Find<Button>(window).First(b => b.IsVisible && Equals(b.Content, "Start test"));
        for (var i = 0; i < 26; i++)
        {
            Move(Center(keep), Center(confirm), (i - 5) / 16.0);
            _down = i > 23;
            await FrameAsync();
        }

        shell.Confirmation.ConfirmCommand.Execute(null);
        _down = false;
        await Task.Delay(700);
        for (var i = 0; i < 66; i++)
        {
            Film.Stress = i / 64.0;
            await ShowAsync(Reading(66 + (7 * Ease(i / 40.0)), 99, 71 + (8 * Ease(i / 40.0)), 219, 1920 + (118 * Ease(i / 8.0))));
            await Task.Delay(30);
            await FrameAsync();
        }

        Film.Stress = 1;
        await apply;
        await Task.Delay(400);
        for (var i = 0; i < 60; i++)
        {
            await ShowAsync(Reading(73 - (6 * Ease(i / 50.0)), 97, 79 - (5 * Ease(i / 50.0)), 212, 2038));
            await FrameAsync();
        }

        await EndAsync();

        // One click on another profile
        page.Tab = 1;
        await Task.Delay(500);
        var tiles = Find<Button>(window).Where(b => b.DataContext is ProfileTile && b.IsVisible).ToList();
        Button Tile(string name) => Find<Button>(window).First(b => b.IsVisible && b.DataContext is ProfileTile tile && tile.Name == name);
        Begin("profiles");
        Mark("tiles", Up<ItemsControl>(tiles[0]));
        var quiet = Center(Tile("Quiet"));
        var fast = Center(Tile("Fast"));
        _pointer = new Point(700, 420);
        for (var i = 0; i < 104; i++)
        {
            if (i < 16)
            {
                Move(new Point(700, 420), quiet, i / 13.0);
            }
            else if (i is >= 54 and < 70)
            {
                Move(quiet, fast, (i - 54) / 12.0);
            }

            _down = i is 16 or 17 or 70 or 71;
            if (i == 17)
            {
                service.Choose("quiet");
                await Task.Delay(400);
            }
            else if (i == 71)
            {
                service.Choose("fast");
                await Task.Delay(400);
            }

            var down = Ease((i - 18) / 32.0);
            var up = Ease((i - 72) / 28.0);
            await ShowAsync(Reading(67 - (3 * down) - (1 * up), 97, 74 - (32 * down) + (44 * up), 212 - (38 * down) + (66 * up), 2038 - (150 * down) + (90 * up)));
            await FrameAsync();
        }

        await EndAsync();
    }

    private async Task NetworkAsync(ShellViewModel shell)
    {
        var page = services.GetRequiredService<NetworkViewModel>();
        shell.NavigateCommand.Execute(ModuleIds.Network);
        await Task.Delay(4500);
        var fastest = Find<Button>(window).First(b => b.IsVisible && Equals(b.Content, "Find the fastest"));
        Begin("network");
        Mark("dns", Up<Border>(fastest));
        double[] speeds = [21.4, 8.2, 14.9, 17.3, 24.8, 31.6];
        _pointer = new Point(820, 760);
        for (var i = 0; i < 118; i++)
        {
            if (i < 16)
            {
                Move(new Point(820, 760), Center(fastest), i / 13.0);
            }

            _down = i is 16 or 17 or 88 or 89;
            for (var row = 0; row < speeds.Length; row++)
            {
                page.Services[row].IsTesting = i >= 18 + (row * 8) && i < 26 + (row * 8);
                if (i == 26 + (row * 8))
                {
                    page.Services[row].Milliseconds = speeds[row];
                }
            }

            if (i == 68)
            {
                page.Services[1].IsFastest = true;
            }

            if (i is >= 70 and < 88)
            {
                var use = Find<Button>(window).First(b => b.IsVisible && b.DataContext is DnsRow { Name: "Cloudflare" });
                Move(Center(fastest), Center(use), (i - 70) / 14.0);
            }

            if (i == 90)
            {
                await page.Services[1].UseCommand.ExecuteAsync(null);
            }

            await FrameAsync();
        }

        await EndAsync();
    }

    /// <summary>The overlay and the crosshair on a transparent ground, to be laid over a game.</summary>
    private async Task OverlayAsync()
    {
        double[] frames = [141, 146, 133, 128, 139, 151, 144, 122, 131, 148, 153, 140, 126, 137, 145, 150, 134, 129, 142, 147];
        foreach (var style in Enum.GetValues<OverlayStyle>())
        {
            var data = new OverlayData { Style = style };
            data.Show([OverlayMetric.Frames, OverlayMetric.Lows, OverlayMetric.GraphicsLoad, OverlayMetric.GraphicsTemperature, OverlayMetric.ProcessorLoad]);
            var host = HudWindows.Create(new OverlayContent { DataContext = data, Margin = new Thickness(18) }, topmost: false);
            (host.Left, host.Top) = (20, 20);
            host.Show();
            for (var i = -40; i < 30; i++)
            {
                var speed = frames[(i + 40) % frames.Length] * (i % 9 == 4 ? 0.86 : 1);
                var load = 97 - (((i + 40) % 7) * 2.5) - ((i + 40) % 11 == 6 ? 22 : 0) - ((i + 40) % 5);
                data.Update(new MetricsSnapshot(46 + ((i + 40) % 4), load, 67, 41, null, null, null, null, null, speed, 97 + (i / 12)), Film.Now);
                Pulse.Step(0.3);
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (i >= 0)
                {
                    SavePng((FrameworkElement)VisualTreeHelper.GetChild(host, 0), $"overlay_{style}_{i:00}", 3);
                }
            }

            host.Close();
        }

        CrosshairConfig[] shapes =
        [
            new() { Size = 8, Gap = 4, Thickness = 2, Color = "#00FF7F" },
            new() { Size = 8, Gap = 4, Thickness = 2, Color = "#00E5FF", CenterDot = true },
            new() { Shape = CrosshairShape.Dot, Size = 5, Color = "#FF3B3B" },
            new() { Shape = CrosshairShape.Circle, Size = 8, Gap = 3, Thickness = 2, Color = "#FFE600", CenterDot = true },
            new() { Shape = CrosshairShape.T, Size = 10, Gap = 4, Thickness = 2, Color = "#FFFFFF" },
        ];
        for (var i = 0; i < shapes.Length; i++)
        {
            var drawing = new CrosshairDrawing { Width = 80, Height = 80, Config = shapes[i] };
            drawing.Measure(new Size(80, 80));
            drawing.Arrange(new Rect(0, 0, 80, 80));
            SavePng(drawing, $"crosshair_{i}", 4);
        }
    }

    private void SavePng(FrameworkElement element, string name, double scale)
    {
        element.UpdateLayout();
        var size = new Size(element.ActualWidth, element.ActualHeight);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
        }

        picture.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    private static GraphicsReading Reading(double temperature, double load, double fan, double watts, double clock)
        => new(Math.Round(temperature), Math.Round(load), Math.Round(fan), Math.Round(watts), Math.Round(clock), 7000, 6.4, 8, "Power limit");

    private void Begin(string name)
    {
        _name = name;
        _cursor.Clear();
        _marks.Clear();
        _down = false;
        var (width, height) = ((int)window.ActualWidth * Scale, (int)window.ActualHeight * Scale);
        _picture = new RenderTargetBitmap(width, height, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        _pixels = new byte[width * height * 4];
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardInput = true };
        foreach (var part in $"-y -loglevel error -f rawvideo -pix_fmt bgra -s {width}x{height} -r {Rate} -i - -c:v libx264 -preset medium -crf 13 -pix_fmt yuv420p".Split(' '))
        {
            start.ArgumentList.Add(part);
        }

        start.ArgumentList.Add(Path.Combine(folder, name + ".mp4"));
        _encoder = Process.Start(start);
    }

    private async Task FrameAsync()
    {
        Film.Now = Film.Now.AddSeconds(1.0 / Rate);
        Pulse.Step(1.0 / Rate);
        await Dispatcher.Yield(DispatcherPriority.Background);
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var area = new Rect(0, 0, window.ActualWidth, window.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(Brushes.Black, null, area);
            context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
        }

        _picture!.Render(drawing);
        _picture.CopyPixels(_pixels, _picture.PixelWidth * 4, 0);
        await _encoder!.StandardInput.BaseStream.WriteAsync(_pixels);
        _cursor.Add([Math.Round(_pointer.X, 1), Math.Round(_pointer.Y, 1), _down ? 1 : 0]);
    }

    private async Task EndAsync()
    {
        _encoder!.StandardInput.Close();
        await _encoder.WaitForExitAsync();
        _encoder.Dispose();
        _report[_name] = new { frames = _cursor.Count, cursor = _cursor.ToArray(), marks = new Dictionary<string, double[]>(_marks) };
        await File.AppendAllTextAsync(Path.Combine(folder, "film.txt"), string.Create(CultureInfo.InvariantCulture, $"{_name}: {_cursor.Count} pictures\n"));
    }

    private void Move(Point from, Point to, double t)
    {
        var e = Ease(t);
        _pointer = new Point(from.X + ((to.X - from.X) * e), from.Y + ((to.Y - from.Y) * e));
    }

    private void Mark(string name, FrameworkElement? element)
    {
        if (element is not null)
        {
            var at = element.TranslatePoint(new Point(0, 0), (UIElement)VisualTreeHelper.GetChild(window, 0));
            _marks[name] = [Math.Round(at.X, 1), Math.Round(at.Y, 1), Math.Round(element.ActualWidth, 1), Math.Round(element.ActualHeight, 1)];
        }
    }

    private Point Center(FrameworkElement element) => On(element, new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    private Point On(FrameworkElement element, Point point) => element.TranslatePoint(point, (UIElement)VisualTreeHelper.GetChild(window, 0));

    private Point Thumb(Slider slider)
        => On(slider, new Point(8 + ((slider.ActualWidth - 16) * (slider.Value - slider.Minimum) / Math.Max(1, slider.Maximum - slider.Minimum)), slider.ActualHeight / 2));

    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - (Math.Pow((-2 * t) + 2, 3) / 2);
    }

    private static T? Up<T>(DependencyObject? from)
        where T : DependencyObject
    {
        for (var node = from is null ? null : VisualTreeHelper.GetParent(from); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is T found && (found is not Border border || border.ActualWidth > 250))
            {
                return found;
            }
        }

        return null;
    }

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var inner in Find<T>(child))
            {
                yield return inner;
            }
        }
    }
}
