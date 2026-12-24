using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using avgstef.App.ViewModels;
using avgstef.Core.Modules;
using avgstef.Core.Notifications;
using avgstef.Core.Performance;
using avgstef.Resources.Controls;
using Microsoft.Extensions.DependencyInjection;

namespace avgstef.App.Demo;

/// <summary>
/// Part of the picture tour: takes the movements of the window apart into strips of pictures, checks on every page that
/// everything ends where it belongs, and measures what a page costs when nothing happens on it.
/// </summary>
internal sealed class MotionTour(string folder, MainWindow window, IServiceProvider services)
{
    // The pictures take time themselves, so the movements run this much slower while they are filmed.
    private const double Slower = 8;

    private readonly List<string> _lines = [];

    public async Task RunAsync()
    {
        var shell = services.GetRequiredService<ShellViewModel>();
        (window.Width, window.Height) = (1440, 900);
        await FilmAsync(shell);
        await ArriveAsync(shell);
        await WithoutMotionAsync(shell);
        await RestAsync(shell);
        await File.WriteAllLinesAsync(Path.Combine(folder, "motion.txt"), _lines);
    }

    private async Task FilmAsync(ShellViewModel shell)
    {
        async Task OpenAsync(string id)
        {
            shell.NavigateCommand.Execute(id);
            await Task.Delay(1800);
        }

        var page = new Rect(228, 0, 1212, 900);
        await OpenAsync(ModuleIds.Changes);
        await StripAsync("tab to the right", () => shell.NavigateCommand.Execute(ModuleIds.Crashes), page, [0, 40, 80, 130, 200, 350]);
        await StripAsync("tab to the left", () => shell.NavigateCommand.Execute(ModuleIds.Changes), page, [0, 40, 80, 130, 200, 350]);
        await StripAsync("area further up", () => shell.NavigateCommand.Execute(ModuleSections.Sessions), new Rect(0, 0, 1440, 900), [0, 80, 180, 320, 520, 900]);

        await OpenAsync(ModuleIds.Changes);
        var changes = services.GetRequiredService<ChangesViewModel>();
        await StripAsync("rows make room", () => changes.ShowUndone = true, page, [0, 60, 120, 180, 260, 420]);
        await StripAsync("rows close up", () => changes.ShowUndone = false, page, [0, 60, 120, 180, 260, 420]);

        await OpenAsync(ModuleSections.Graphics);
        var performance = services.GetRequiredService<PerformanceViewModel>();
        await StripAsync("another profile", () => performance.Profiles.First(p => p.Id == PerformanceProfiles.Fast).UseCommand.Execute(null), page, [0, 60, 120, 200, 300, 500]);
        performance.Profiles.First(p => p.Id == PerformanceProfiles.Standard).UseCommand.Execute(null);
        await OpenAsync(ModuleSections.Fans);
        performance.CurveCommand.Execute("Quiet");
        await Task.Delay(900);
        await StripAsync("another fan curve", () => performance.CurveCommand.Execute("Cool"), page, [0, 60, 120, 200, 300, 500]);

        await OpenAsync(ModuleIds.Care);
        var care = services.GetRequiredService<CareViewModel>();
        Task? scan = null;
        await StripAsync("care checking", () => scan = care.ScanCommand.ExecuteAsync(null), page, [100, 300, 420, 600, 900, 1200], 2);
        await scan!;

        await OpenAsync(ModuleIds.Crashes);
        var more = Find<Expander>(window).First();
        await StripAsync("steps unfold", () => more.IsExpanded = true, page, [0, 60, 120, 180, 260, 420]);
        await StripAsync("question", () => _ = shell.Confirmation.ConfirmAsync("Apply 3 tweaks?", "avgstef saves the current values first.", "Apply"), new Rect(0, 0, 1440, 900), [0, 40, 80, 130, 200, 350]);
        shell.Confirmation.CancelCommand.Execute(null);
        await StripAsync("bell", () => services.GetRequiredService<INotificationService>().Post(NotificationSeverity.Info, "Sample", "Only to see the bell."), new Rect(1230, 0, 80, 56), [0, 120, 280, 450, 610, 900]);
    }

    /// <summary>Every page of every area: after its movements each part stands in its place and shows its real value.</summary>
    private async Task ArriveAsync(ShellViewModel shell)
    {
        var (numbers, meters, sliders) = (0, 0, 0);
        foreach (var tab in ModuleSections.Areas.SelectMany(a => a.Tabs))
        {
            shell.NavigateCommand.Execute(tab.Target);
            await Task.Delay(1900);
            var wrong = new List<string>();
            foreach (var part in Find<FrameworkElement>(window).Where(p => p.IsVisible))
            {
                if (part.RenderTransform is TransformGroup { Children: [ScaleTransform size, TranslateTransform move] } && !part.IsMouseOver
                    && (Math.Abs(move.X) > 0.01 || Math.Abs(move.Y) > 0.01 || Math.Abs(size.ScaleX - 1) > 0.001))
                {
                    wrong.Add($"{part.GetType().Name} {part.Name} stands at {move.X:0.0} {move.Y:0.0} x{size.ScaleX:0.00}");
                }

                switch (part)
                {
                    case TextBlock text when CountUp.GetText(text) is { } wanted:
                        numbers++;
                        if (text.Text != wanted)
                        {
                            // A live value may be on its way again.
                            await Task.Delay(400);
                            if (text.Text != CountUp.GetText(text))
                            {
                                wrong.Add($"shows {text.Text} instead of {wanted}");
                            }
                        }

                        break;
                    case MeterFill meter:
                        meters++;
                        if (Math.Abs(meter.Shown - meter.Share) > 0.02)
                        {
                            wrong.Add($"meter at {meter.Shown:0.00} instead of {meter.Share:0.00}");
                        }

                        break;
                    case Slider slider when Glide.GetOn(slider):
                        sliders++;
                        if (Math.Abs(Glide.GetShown(slider) - slider.Value) > 0.01 || Find<Track>(slider).FirstOrDefault() is not { } track || Math.Abs(track.Value - slider.Value) > 0.01)
                        {
                            wrong.Add($"slider at {Glide.GetShown(slider):0.0} instead of {slider.Value:0.0}");
                        }

                        break;
                }
            }

            if (shell.HasTabs && Find<SlidingMark>(window).First() is var mark)
            {
                var chosen = Find<RadioButton>(window).First(r => r.GroupName == "PageTab" && r.IsChecked == true);
                var at = chosen.TransformToVisual(mark).Transform(new Point(0, chosen.ActualHeight));
                if (Math.Abs(mark.Target.X - at.X) > 1 || Math.Abs(mark.Target.Bottom - at.Y) > 1 || Math.Abs(mark.Target.Width - chosen.ActualWidth) > 1)
                {
                    wrong.Add($"the line is at {mark.Target} and the tab {chosen.Content} at {at.X:0},{at.Y:0} with {chosen.ActualWidth:0}");
                }
            }

            _lines.Add(wrong.Count == 0 ? $"ok: {ModuleSections.PathOf(tab.Target)}" : $"WRONG: {ModuleSections.PathOf(tab.Target)}: {string.Join("; ", wrong.Take(6))}");
        }

        _lines.Add($"looked at {numbers} numbers, {meters} meters and {sliders} sliders");
    }

    /// <summary>With animations off everything is there at once.</summary>
    private async Task WithoutMotionAsync(ShellViewModel shell)
    {
        MotionSettings.AnimationsEnabled = false;
        try
        {
            shell.NavigateCommand.Execute(ModuleSections.Sessions);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var moving = Find<FrameworkElement>(window).Count(p => p.IsVisible && p.HasAnimatedProperties);
            var meters = Find<MeterFill>(window).Where(m => m.IsVisible).ToList();
            var numbers = Find<TextBlock>(window).Where(t => t.IsVisible && CountUp.GetText(t) is not null).ToList();
            var right = meters.Count > 0 && numbers.Count > 0 && meters.All(m => Math.Abs(m.Shown - m.Share) < 0.001) && numbers.All(t => t.Text == CountUp.GetText(t));
            _lines.Add($"{(right ? "ok" : "WRONG")}: without animations {meters.Count} meters and {numbers.Count} numbers are there at once ({moving} parts still hold an old animation)");
        }
        finally
        {
            MotionSettings.AnimationsEnabled = true;
        }
    }

    /// <summary>What the processor does while a page is open and nothing happens on it, with and without animations.</summary>
    private async Task RestAsync(ShellViewModel shell)
    {
        // The overlay and the widgets move by themselves and would be counted as well.
        services.GetRequiredService<OverlayViewModel>().IsEnabled = false;
        foreach (var widget in services.GetRequiredService<WidgetsViewModel>().Widgets)
        {
            widget.Switch.IsOn = false;
        }

        foreach (var (id, name) in new[] { (ModuleIds.Changes, "Changes"), (ModuleSections.Sessions, "Sessions"), (ModuleIds.Dashboard, "This PC"), (ModuleSections.Graphics, "Graphics card") })
        {
            shell.NavigateCommand.Execute(id);
            await Task.Delay(4000);
            var with = await LoadAsync();
            MotionSettings.AnimationsEnabled = false;
            await Task.Delay(1000);
            var without = await LoadAsync();
            MotionSettings.AnimationsEnabled = true;
            _lines.Add(string.Create(CultureInfo.InvariantCulture, $"{name} at rest: {with:0.0}% of one processor core, {without:0.0}% without animations"));
        }
    }

    private static async Task<double> LoadAsync()
    {
        using var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        var watch = Stopwatch.StartNew();
        await Task.Delay(5000);
        process.Refresh();
        return (process.TotalProcessorTime - before) / watch.Elapsed * 100;
    }

    private async Task StripAsync(string name, Action action, Rect area, int[] moments, double slower = Slower)
    {
        var speed = MotionSettings.SpeedFactor;
        MotionSettings.SpeedFactor = slower;
        try
        {
            var pictures = new List<(double At, BitmapSource Picture)>();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            action();
            var watch = Stopwatch.StartNew();
            foreach (var moment in moments)
            {
                // At least one drawn frame, so that the first picture shows the beginning and not the state before it.
                do
                {
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    await Task.Delay(8);
                }
                while (watch.Elapsed.TotalMilliseconds / slower < moment);

                pictures.Add((watch.Elapsed.TotalMilliseconds / slower, Take(area)));
            }

            Save(name, pictures, area);
        }
        finally
        {
            MotionSettings.SpeedFactor = speed;
        }

        await Task.Delay(1200);
    }

    private RenderTargetBitmap Take(Rect area)
    {
        var content = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(Brushes.Black, null, new Rect(area.Size));
            context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, new Rect(area.Size));
        }

        var picture = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        picture.Freeze();
        return picture;
    }

    private void Save(string name, List<(double At, BitmapSource Picture)> pictures, Rect area)
    {
        var scale = Math.Min(3, 620 / area.Width);
        var (width, height) = (area.Width * scale, area.Height * scale);
        const int columns = 3;
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(Brushes.Black, null, new Rect(0, 0, columns * (width + 8), Math.Ceiling(pictures.Count / (double)columns) * (height + 26)));
            for (var i = 0; i < pictures.Count; i++)
            {
                var corner = new Point(i % columns * (width + 8), i / columns * (height + 26));
                context.DrawText(new FormattedText($"{pictures[i].At:0} ms", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.White, 1), new Point(corner.X + 4, corner.Y + 3));
                context.DrawImage(pictures[i].Picture, new Rect(corner.X, corner.Y + 22, width, height));
            }
        }

        var sheet = new RenderTargetBitmap((int)(columns * (width + 8)), (int)(Math.Ceiling(pictures.Count / (double)columns) * (height + 26)), 96, 96, PixelFormats.Pbgra32);
        sheet.Render(drawing);
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(sheet));
        using var file = File.Create(Path.Combine(folder, $"motion {name}.jpg"));
        encoder.Save(file);
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var deeper in Find<T>(child))
            {
                yield return deeper;
            }
        }
    }
}
