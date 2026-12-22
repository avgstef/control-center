using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using avgstef.App.Hud;
using avgstef.App.ViewModels;
using avgstef.Core.BlindTest;
using avgstef.Core.Hud;
using avgstef.Core.Modules;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.DependencyInjection;

namespace avgstef.App.Demo;

/// <summary>
/// "avgstef.exe --capture folder" walks through the demo and saves a picture of every page, plus every binding error
/// it met on the way. The build uses it to check the look on a real Windows machine.
/// </summary>
internal sealed class CaptureTour
{
    private const string Argument = "--capture";

    private readonly string _folder;
    private readonly MainWindow _window;
    private readonly IServiceProvider _services;
    private int _number;

    public CaptureTour(string folder, MainWindow window, IServiceProvider services)
    {
        _folder = folder;
        _window = window;
        _services = services;
    }

    public static string? FolderFrom(string[] args)
    {
        var at = Array.FindIndex(args, a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));
        if (at < 0 || at + 1 >= args.Length)
        {
            return null;
        }

        var folder = Path.GetFullPath(args[at + 1]);
        Directory.CreateDirectory(folder);
        PresentationTraceSources.Refresh();
        var writer = new TextWriterTraceListener(Path.Combine(folder, "bindings.txt"));
        PresentationTraceSources.DataBindingSource.Listeners.Add(writer);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        Trace.AutoFlush = true;
        return folder;
    }

    public async Task RunAsync()
    {
        try
        {
            _window.AlwaysMove = true;
            _window.WindowState = WindowState.Normal;
            (_window.MaxWidth, _window.Width, _window.Height) = (1440, 1440, 900);
            _window.Activate();
            var shell = _services.GetRequiredService<ShellViewModel>();

            await Task.Delay(3500);
            Save("play");
            var play = _services.GetRequiredService<PlayViewModel>();
            play.Selected = play.Games.ElementAtOrDefault(1);
            await Task.Delay(1800);
            Save("play second game");
            var launching = play.PlayCommand.ExecuteAsync(null);
            await Task.Delay(1700);
            Save("launch");
            await launching;
            await Task.Delay(1200);

            shell.NavigateCommand.Execute(ModuleIds.Overlay);
            await Task.Delay(1800);
            Save("overlay line");
            var overlay = _services.GetRequiredService<OverlayViewModel>();
            overlay.IsEnabled = true;
            overlay.OnlyInGames = false;
            overlay.StyleIndex = 1;
            overlay.CornerIndex = 3;
            await Task.Delay(1500);
            Save("overlay panel");
            overlay.StyleIndex = 2;
            await Task.Delay(1500);
            Save("overlay bars");

            shell.NavigateCommand.Execute(ModuleIds.Widgets);
            foreach (var widget in _services.GetRequiredService<WidgetsViewModel>().Widgets)
            {
                widget.Switch.IsOn = true;
            }

            await Task.Delay(2200);
            Save("widgets");
            foreach (var other in Application.Current.Windows.OfType<Window>().Where(w => w != _window && w.IsVisible && w.ActualWidth > 0).ToList())
            {
                Save("desktop window", other);
            }

            _window.WindowState = WindowState.Minimized;
            await Task.Delay(2500);
            SaveScreen("desktop");
            _window.WindowState = WindowState.Normal;
            await Task.Delay(500);

            shell.NavigateCommand.Execute(ModuleIds.BlindTest);
            await Task.Delay(1800);
            Save("blind test");
            var blind = _services.GetRequiredService<BlindTestViewModel>();
            blind.SelectCommand.Execute(blind.Options.Last(o => o.Definition.RunsInsideApp));
            await blind.StartCommand.ExecuteAsync(null);
            var service = _services.GetRequiredService<BlindTestService>();
            for (var i = 0; i < BlindTestRun.DefaultRounds; i++)
            {
                while (service.Phase == BlindPhase.Switching)
                {
                    await Task.Delay(50);
                }

                if (i == 4)
                {
                    await Task.Delay(500);
                    Save("blind test round");
                }

                await service.GuessAsync(i % 5 == 4 ? BlindChoice.B : service.Run!.CurrentSetup);
            }

            await Task.Delay(1500);
            Save("blind test revealing");
            await Task.Delay(3500);
            Save("blind test result");

            shell.NavigateCommand.Execute(ModuleIds.Tune);
            await Task.Delay(9000);
            Save("tune");
            _services.GetRequiredService<TuneViewModel>().Level = 3;
            await Task.Delay(1500);
            Save("tune extreme");

            shell.NavigateCommand.Execute(ModuleIds.Care);
            await Task.Delay(1200);
            var care = _services.GetRequiredService<CareViewModel>().ScanCommand.ExecuteAsync(null);
            await Task.Delay(1700);
            Save("care checking");
            await care;
            await Task.Delay(1200);
            Save("care result");

            shell.NavigateCommand.Execute(ModuleIds.Settings);
            await Task.Delay(1500);
            Save("settings");
            shell.NavigateCommand.Execute(ModuleIds.Gaming);
            await Task.Delay(1500);
            Save("detail page");

            (_window.Width, _window.Height) = (1100, 680);
            foreach (var id in new[] { ModuleIds.Home, ModuleIds.Overlay, ModuleIds.Widgets, ModuleIds.BlindTest, ModuleIds.Tune, ModuleIds.Care })
            {
                shell.NavigateCommand.Execute(id);
                await Task.Delay(1500);
                Save("small " + id);
            }

            (_window.Width, _window.Height) = (1440, 900);
            shell.NavigateCommand.Execute(ModuleIds.Home);
            await Task.Delay(20000);
            Save("play after a while");
            SaveScreen("screen");
            _services.GetRequiredService<HudConfigStore>().Update(c => c.Overlay.Enabled = false);
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(_folder, "error.txt"), ex.ToString());
        }
    }

    /// <summary>What is really on the screen, to see that the overlay and the widgets sit where they should.</summary>
    private void SaveScreen(string name)
    {
        var area = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var picture = new System.Drawing.Bitmap(area.Width, area.Height);
        using (var graphics = System.Drawing.Graphics.FromImage(picture))
        {
            graphics.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
        }

        picture.Save(Path.Combine(_folder, $"{++_number:00} {name}.jpg"), System.Drawing.Imaging.ImageFormat.Jpeg);
    }

    private void Save(string name, Window? window = null)
    {
        window ??= _window;
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var area = new Rect(0, 0, window.ActualWidth, window.ActualHeight);
            context.DrawRectangle(window == _window ? Brushes.Black : Brushes.DarkSlateGray, null, area);
            context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
        }

        picture.Render(drawing);
        var encoder = new JpegBitmapEncoder { QualityLevel = 86 };
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(_folder, $"{++_number:00} {name}.jpg"));
        encoder.Save(file);
    }
}
