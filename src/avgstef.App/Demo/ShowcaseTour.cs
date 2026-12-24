using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.App.Views;
using avgstef.Core.Configuration;
using avgstef.Core.Modules;
using avgstef.Core.Performance;
using avgstef.Resources.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace avgstef.App.Demo;

/// <summary>
/// Films somebody using avgstef. The real mouse and keyboard of the machine operate the real window, everything runs slower
/// by <see cref="Film.Slower"/>, and one picture is taken for every sixtieth of a second of the film. So each movement is as
/// smooth as on a fast screen, on any machine.
/// </summary>
internal sealed partial class ShowcaseTour(string folder, MainWindow window, IServiceProvider services)
{
    private const int Rate = 60;
    private const double Scale = 2;

    private readonly Stopwatch _wall = new();
    private readonly List<double[]> _cursor = [];
    private readonly Dictionary<string, double> _times = [];
    private readonly Dictionary<string, double[]> _places = [];
    private Process? _encoder;
    private RenderTargetBitmap? _picture;
    private byte[] _pixels = [];
    private Point _pointer = new(860, 640);
    private bool _down;
    private int _late;
    private string _script = string.Empty;

    private ShellViewModel Shell => services.GetRequiredService<ShellViewModel>();

    /// <summary>Before the first page is opened: only the own recording is shown, and nothing is fetched from a store.</summary>
    public static async Task PrepareAsync(IServiceProvider services)
    {
        await services.GetRequiredService<ISettingsService>().UpdateAsync(s => s.ShowGameFootage = false);
        if (Environment.GetEnvironmentVariable("AVGSTEF_FILM_CLIP") is { Length: > 0 } clip)
        {
            services.GetRequiredService<FootageService>().Choose(FilmGames.All[0], Path.GetFullPath(clip));
        }
    }

    public async Task RunAsync(string scene)
    {
        try
        {
            (window.MaxWidth, window.Left, window.Top, window.Width, window.Height) = (1440, 0, 0, 1440, 810);
            window.Topmost = true;
            window.Activate();
            Film.Card = Reading(62, 41);
            await Task.Delay(4000);
            switch (scene)
            {
                case "home": await HomeAsync(); break;
                case "fans": await FansAsync(); break;
                case "tune": await TuneAsync(); break;
                case "care": await CareAsync(); break;
                case "match": await MatchAsync(); break;
                case "sessions": await SessionsAsync(); break;
                default: _script = scene; await GuideAsync(scene); break;
            }
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "error.txt"), ex.ToString());
        }
    }

    // ------------------------------------------------------------------ Scenes

    private async Task HomeAsync()
    {
        await OpenAsync(ModuleIds.Home, 5000);
        await BeginAsync("home", new Point(980, 330));
        await HoldAsync(1.5);
        await ClickAsync(() => Tile("SuperTuxKart"), 0.75);
        await HoldAsync(1.0);
        await ClickAsync(() => Tile("Red Eclipse"), 0.5);
        await HoldAsync(1.0);
        Time("search");
        await KeysAsync(0x11, 0x4B);
        await HoldAsync(0.35);
        foreach (var key in "FAN")
        {
            await KeysAsync((byte)key);
            await HoldAsync(0.13);
        }

        await HoldAsync(0.45);
        await ClickAsync(() => PopupItem("Fans"), 0.7);
        Time("fans");
        await HoldAsync(1.1);
        await EndAsync();
    }

    private async Task FansAsync()
    {
        var page = services.GetRequiredService<PerformanceViewModel>();
        await OpenAsync(ModuleSections.Fans, 1500);
        page.CurveCommand.Execute("Balanced");
        await Task.Delay(1500);
        var editor = Find<FanCurveEditor>(window).First(e => e.IsVisible);
        await BeginAsync("fans", new Point(520, 560));
        Place("editor", editor);
        await HoldAsync(0.7);
        await ClickAsync(() => Button("Quiet"), 0.6);
        await HoldAsync(0.9);
        await ClickAsync(() => Button("Cool"), 0.45);
        Film.Card = Reading(58, 62);
        await HoldAsync(0.9);

        // A point of the curve, dragged by hand
        var point = page.Fan.Curve[2];
        await MoveAsync(() => OnWindow(editor, editor.PlaceOf(point)), 0.55);
        await PressAsync(true);
        var from = _pointer;
        await GlideAsync(from, new Point(from.X + 14, from.Y - 34), 0.85);
        await HoldAsync(0.15);
        await PressAsync(false);
        Film.Card = Reading(54, 71);
        await HoldAsync(0.7);
        Time("profile");
        await ClickAsync(() => TabOf("Graphics card"), 0.65);
        await HoldAsync(0.9);
        await ClickAsync(() => Profile("Fast"), 0.65);
        Film.Card = Reading(57, 78);
        await HoldAsync(1.5);
        await EndAsync();
    }

    private async Task TuneAsync()
    {
        await OpenAsync(ModuleIds.TweakCheck, 1500);
        await OpenAsync(ModuleIds.Tune, 12000);
        await OpenAsync(ModuleSections.Graphics, 2500);
        await BeginAsync("tune", new Point(520, 170));
        await HoldAsync(0.35);
        await ClickAsync(() => Rail("Tune"), 0.6);
        await HoldAsync(1.0);
        await ClickAsync(() => Segment("Extreme"), 0.65);
        await HoldAsync(1.0);
        await ClickAsync(() => Segment("Balanced"), 0.4);
        await HoldAsync(1.0);
        Time("check");
        await ClickAsync(() => TabOf("Check a tweak"), 0.6);
        await HoldAsync(0.8);
        await ClickAsync(() => Button("Show an example"), 0.6);
        await HoldAsync(0.5);
        await MoveAsync(() => new Point(1010, 560), 0.7);
        await HoldAsync(2.8);
        await EndAsync();
    }

    private async Task CareAsync()
    {
        await OpenAsync(ModuleIds.Changes, 1500);
        await OpenAsync(ModuleIds.TweakCheck, 1500);
        await BeginAsync("care", new Point(620, 420));
        await HoldAsync(0.3);
        await ClickAsync(() => Rail("Care"), 0.6);
        await HoldAsync(0.8);
        await ClickAsync(() => Button("Check now"), 0.7);
        await MoveAsync(() => new Point(1010, 520), 0.8);
        await HoldAsync(3.2);
        Time("changes");
        await ClickAsync(() => TabOf("Changes"), 0.7);
        await HoldAsync(1.0);
        await ClickAsync(() => Find<Button>(window).First(b => b is { IsVisible: true, Content: "Put back" } && b.DataContext is ChangeItem { Name: "Spotify" }), 0.75);
        await HoldAsync(0.8);
        await ClickAsync(() => Find<Button>(window).Last(b => b is { IsVisible: true } && Equals(b.Content, "Put back") && b.DataContext is ConfirmationService), 0.5);
        await HoldAsync(1.7);
        await EndAsync();
    }

    private async Task MatchAsync()
    {
        await OpenAsync(ModuleIds.Changes, 1500);
        await BeginAsync("match", new Point(760, 430));
        await HoldAsync(0.25);
        await ClickAsync(() => Rail("Games"), 0.6);
        await HoldAsync(0.6);
        await ClickAsync(() => TabOf("Match check"), 0.6);
        await HoldAsync(0.5);
        await ClickAsync(() => Button("Check now"), 0.6);
        await MoveAsync(() => new Point(900, 560), 0.6);
        await HoldAsync(2.9);
        Time("home");
        await ClickAsync(() => Rail("Home"), 0.6);
        await HoldAsync(0.8);
        await ClickAsync(() => Find<Button>(window).First(b => b.IsVisible && b.Command == services.GetRequiredService<HomeViewModel>().PlayCommand), 0.6);
        await HoldAsync(0.5);
        await EndAsync();
    }

    private async Task SessionsAsync()
    {
        await OpenAsync(ModuleIds.Home, 3000);
        await BeginAsync("sessions", new Point(420, 380));
        await HoldAsync(0.3);
        await ClickAsync(() => Rail("Games"), 0.55);
        await HoldAsync(0.35);
        await ClickAsync(() => TabOf("Sessions"), 0.5);
        await HoldAsync(0.3);
        await MoveAsync(() => new Point(1080, 470), 0.8);
        await HoldAsync(3.4);
        await EndAsync();
    }

    // ------------------------------------------------------------------ What can be clicked

    private Button Button(string text) => Find<Button>(window).First(b => b.IsVisible && b.IsEnabled && Equals(b.Content, text));

    private Button Rail(string title) => Find<Button>(window).First(b => b.IsVisible && b.DataContext is NavItemViewModel && Equals(b.Content, title));

    private RadioButton TabOf(string title) => Find<RadioButton>(window).First(r => r.IsVisible && r.GroupName == "PageTab" && Equals(r.Content, title));

    private Button Segment(string text) => Find<SegmentBar>(window).Where(s => s.IsVisible).SelectMany(Find<Button>).First(b => Equals(b.Content, text));

    private Button Profile(string name) => Find<Button>(window).First(b => b.IsVisible && b.DataContext is ProfileTile tile && tile.Name == name);

    private Button Tile(string name) => Find<Button>(window).First(b => b.IsVisible && b.DataContext is HomeGame game && game.Item.Name == name && b.ActualHeight > 100);

    private ListBoxItem PopupItem(string title) => Find<Popup>(window).Where(p => p is { IsOpen: true, Child: not null }).SelectMany(p => Find<ListBoxItem>(p.Child)).First(i => i.DataContext is FoundItem item && item.Title == title);

    // ------------------------------------------------------------------ Hand and time

    private async Task OpenAsync(string target, int milliseconds)
    {
        Shell.NavigateCommand.Execute(target);
        await Task.Delay(milliseconds);
    }

    private async Task HoldAsync(double seconds)
    {
        for (var i = 0; i < seconds * Rate; i++)
        {
            await FrameAsync();
        }
    }

    private async Task MoveAsync(Func<Point> to, double seconds)
    {
        var from = _pointer;
        var target = to();
        await GlideAsync(from, target, seconds, bend: Math.Min(26, (target - from).Length * 0.05));
    }

    /// <summary>Quick at the start, slow at the end and never quite straight, as a hand does it.</summary>
    private async Task GlideAsync(Point from, Point to, double seconds, double bend = 0)
    {
        var way = to - from;
        var side = way.Length > 0 ? new Vector(-way.Y, way.X) / way.Length : new Vector();
        var pictures = Math.Max(2, (int)Math.Round(seconds * Rate));
        for (var i = 1; i <= pictures; i++)
        {
            var t = i / (double)pictures;
            var e = t * t * t * (10 + (t * ((6 * t) - 15)));
            e = (0.35 * (1 - Math.Pow(1 - t, 3))) + (0.65 * e);
            _pointer = from + (way * e) + (side * (Math.Sin(Math.PI * e) * bend));
            SetCursorPos((int)Math.Round(_pointer.X), (int)Math.Round(_pointer.Y));
            await FrameAsync();
        }
    }

    private async Task ClickAsync(Func<FrameworkElement> find, double seconds)
    {
        await MoveAsync(() => Middle(find()), seconds);
        await HoldAsync(0.1);
        await PressAsync(true);
        await HoldAsync(0.07);
        await PressAsync(false);
    }

    private async Task PressAsync(bool down)
    {
        _down = down;
        MouseEvent(down ? 0x0002u : 0x0004u, 0, 0, 0, UIntPtr.Zero);
        await FrameAsync();
    }

    private async Task KeysAsync(params byte[] keys)
    {
        foreach (var key in keys)
        {
            KeyEvent(key, 0, 0, UIntPtr.Zero);
        }

        await FrameAsync();
        foreach (var key in keys.Reverse())
        {
            KeyEvent(key, 0, 2, UIntPtr.Zero);
        }

        await FrameAsync();
    }

    private Point Middle(FrameworkElement element) => OnWindow(element, new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    private static Point OnWindow(FrameworkElement element, Point point) => element.PointToScreen(point);

    private static GraphicsReading Reading(double temperature, double fan) => new(temperature, 97, fan, 212, 1905, 7000, 6.4, 8, "Power limit");

    // ------------------------------------------------------------------ Pictures

    private async Task BeginAsync(string name, Point pointer)
    {
        _pointer = pointer;
        SetCursorPos((int)pointer.X, (int)pointer.Y);
        await Task.Delay(700);
        Pulse.IsByHand = true;
        MotionSettings.SpeedFactor = Film.Slower;
        if (IsDraft)
        {
            _picture = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            _name = name;
            _wall.Restart();
            return;
        }

        var (width, height) = ((int)(window.ActualWidth * Scale), (int)(window.ActualHeight * Scale));
        _picture = new RenderTargetBitmap(width, height, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        _pixels = new byte[width * height * 4];
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
        foreach (var part in $"-y -loglevel error -f rawvideo -pix_fmt bgra -s {width}x{height} -r {Rate} -i - -c:v libx264 -preset veryfast -crf 15 -pix_fmt yuv420p".Split(' '))
        {
            start.ArgumentList.Add(part);
        }

        start.ArgumentList.Add(Path.Combine(folder, name + ".mp4"));
        _encoder = Process.Start(start);
        _name = name;
        _wall.Restart();
    }

    private string _name = string.Empty;

    private void Time(string name) => _times[name] = _cursor.Count / (double)Rate;

    private void Place(string name, FrameworkElement element)
    {
        var at = OnWindow(element, new Point());
        _places[name] = [at.X, at.Y, element.ActualWidth, element.ActualHeight];
    }

    private async Task FrameAsync()
    {
        var due = (_cursor.Count + 1) / (double)Rate * Film.Slower;
        if (_wall.Elapsed.TotalSeconds > due + (Film.Slower / Rate))
        {
            _late++;
        }

        do
        {
            await Task.Delay(4);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        while (_wall.Elapsed.TotalSeconds < due);

        Film.Now = Film.Now.AddSeconds(1.0 / Rate);
        Pulse.Step(1.0 / Rate);
        await Dispatcher.Yield(DispatcherPriority.Background);
        _cursor.Add([Math.Round(_pointer.X, 1), Math.Round(_pointer.Y, 1), _down ? 1 : 0]);
        if (IsDraft)
        {
            return;
        }

        Draw(_picture!);
        _picture!.CopyPixels(_pixels, _picture.PixelWidth * 4, 0);
        await _encoder!.StandardInput.BaseStream.WriteAsync(_pixels);
    }

    private void Draw(RenderTargetBitmap picture)
    {
        var area = new Rect(0, 0, window.ActualWidth, window.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(Brushes.Black, null, area);
            context.DrawRectangle(new VisualBrush((Visual)VisualTreeHelper.GetChild(window, 0)) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);

            // A menu or the search list is a window of its own and has to be laid on top.
            foreach (var popup in Find<Popup>(window).Where(p => p is { IsOpen: true, Child: FrameworkElement { IsLoaded: true } }))
            {
                // The outermost part of that window, because the child itself is moved inside it by its margin.
                Visual root = popup.Child;
                while (VisualTreeHelper.GetParent(root) is Visual parent)
                {
                    root = parent;
                }

                var bounds = VisualTreeHelper.GetDescendantBounds(root);
                if (!bounds.IsEmpty)
                {
                    context.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds, Stretch = Stretch.Fill }, null, new Rect(root.PointToScreen(bounds.TopLeft), bounds.Size));
                }
            }
        }

        picture.Render(drawing);
    }

    private async Task EndAsync()
    {
        if (_encoder is not null)
        {
            _encoder.StandardInput.Close();
            await _encoder.WaitForExitAsync();
            _encoder.Dispose();
        }

        var report = new { frames = _cursor.Count, cursor = _cursor, times = _times, places = _places, beats = _beats, looks = _looks };
        await File.WriteAllTextAsync(Path.Combine(folder, _name + ".json"), JsonSerializer.Serialize(report));
        await File.WriteAllTextAsync(Path.Combine(folder, "film.txt"), string.Create(CultureInfo.InvariantCulture, $"{_name}: {_cursor.Count} pictures in {_wall.Elapsed.TotalSeconds:0} s, {_late} late\n"));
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

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", EntryPoint = "mouse_event")]
    private static extern void MouseEvent(uint flags, int x, int y, uint data, UIntPtr extra);

    [DllImport("user32.dll", EntryPoint = "keybd_event")]
    private static extern void KeyEvent(byte key, byte scan, uint flags, UIntPtr extra);
}
