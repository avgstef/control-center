using avgstef.Core.Configuration;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.App.Views;
using avgstef.Core.BlindTest;
using avgstef.Core.Gaming;
using avgstef.Core.Hud;
using avgstef.Core.Modules;
using avgstef.Core.Performance;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.DependencyInjection;

namespace avgstef.App.Demo;

/// <summary>
/// "avgstef.exe --capture folder" walks through the demo and saves a picture of every page, plus every binding error
/// it met on the way. The build uses it to check the look on a real Windows machine. With "--real" it opens the
/// detail pages of the normal app instead, which only read from the PC until something is confirmed.
/// </summary>
internal sealed class CaptureTour
{
    private const string Argument = "--capture";

    private const string RealArgument = "--real";

    private readonly string _folder;
    private readonly MainWindow _window;
    private readonly IServiceProvider _services;
    private readonly List<string> _problems = [];
    private string _doing = "start";
    private int _number;

    public CaptureTour(string folder, MainWindow window, IServiceProvider services)
    {
        _folder = folder;
        _window = window;
        _services = services;
        Application.Current.DispatcherUnhandledException += (_, e) => _problems.Add($"{_doing}: {e.Exception}");
        TaskScheduler.UnobservedTaskException += (_, e) => { lock (_problems) { _problems.Add($"{_doing} (background): {e.Exception}"); } };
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

    public static bool IsReal(string[] args) => args.Contains(RealArgument, StringComparer.OrdinalIgnoreCase);

    public async Task RunRealAsync()
    {
        try
        {
            _number = 40;
            _window.WindowState = WindowState.Normal;
            (_window.MaxWidth, _window.Width, _window.Height) = (1440, 1440, 900);
            var shell = _services.GetRequiredService<ShellViewModel>();
            foreach (var id in ModuleSections.Areas.SelectMany(a => a.Tabs).Select(t => t.Target).Where(t => t is not (ModuleIds.Home or ModuleIds.Games or ModuleIds.Tune or ModuleIds.Care or ModuleIds.BlindTest or ModuleIds.Widgets) && !t.StartsWith(ModuleIds.Overlay, StringComparison.Ordinal)))
            {
                shell.NavigateCommand.Execute(id);
                await Task.Delay(9000);
                var name = ModuleSections.PathOf(id)!.Replace(" › ", " ", StringComparison.Ordinal).ToLowerInvariant();
                Save("real " + name);
                var style = _window.FindResource("TabTile");
                var tabs = Find<RadioButton>(_window).Where(r => ReferenceEquals(r.Style, style)).ToList();
                foreach (var tab in tabs.Skip(1))
                {
                    tab.IsChecked = true;
                    await Task.Delay(4000);
                    Save($"real {name} {tab.Content}");
                }
            }

            // A switch that is no longer offered, turned on by an earlier version. The note about it is taken back at once.
            var backups = _services.GetRequiredService<Core.Optimization.ITweakBackupStore>();
            var vbs = Modules.Optimization.TweakCatalog.All.Single(t => t.Id == "security.vbs");
            await backups.SaveAsync([new(vbs.Id, vbs.Changes[0].Hive, vbs.Changes[0].KeyPath, vbs.Changes[0].ValueName, false, null, null, null, DateTimeOffset.Now)]);
            shell.NavigateCommand.Execute(ModuleIds.Tune);
            await Task.Delay(1500);
            shell.NavigateCommand.Execute(ModuleIds.Optimization);
            await Task.Delay(6000);
            Save("real optimization retired switch");
            await backups.DeleteAsync(vbs.Id);

            var settings = _services.GetRequiredService<SettingsViewModel>();
            shell.NavigateCommand.Execute(ModuleIds.Settings);
            await Task.Delay(1500);
            await settings.CheckVersionCommand.ExecuteAsync(null);
            await _services.GetRequiredService<ProblemReportService>().WriteAsync();
            var scroller = Find<ScrollViewer>((DependencyObject)_window.FindName("PageHost")).First(s => s.ScrollableHeight > 200);
            for (var part = 1; part <= 6; part++)
            {
                scroller.ScrollToVerticalOffset(scroller.ScrollableHeight * (part - 1) / 5);
                await Task.Delay(900);
                Save($"real settings {part}");
            }

            foreach (var report in Directory.EnumerateFiles(_services.GetRequiredService<ProblemReportService>().Folder, "*.txt"))
            {
                File.Copy(report, Path.Combine(_folder, "report.txt"), overwrite: true);
            }

            await File.WriteAllLinesAsync(Path.Combine(_folder, "robot real.txt"), _problems.Prepend($"{_problems.Count} problems on the real pages"));
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(_folder, "error real.txt"), ex.ToString());
        }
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

            var home = _services.GetRequiredService<HomeViewModel>();
            for (var i = 0; i < 40 && !FootageView.HasPlayed && FootageView.LastProblem is null; i++)
            {
                await Task.Delay(1000);
            }

            await File.WriteAllTextAsync(Path.Combine(_folder, "footage.txt"),
                $"played: {FootageView.HasPlayed}\nproblem: {FootageView.LastProblem}\nmedia: {home.Media}\n");
            await Task.Delay(3000);
            Save("home");
            SaveScreen("home on screen");
            await FootageAsync(home);
            shell.NavigateCommand.Execute(ModuleIds.Games);
            await Task.Delay(3000);
            Save("games");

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

            await ShowNewPagesAsync(shell);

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

            await ShowMemoryAsync(shell);
            await new MotionTour(_folder, _window, _services).RunAsync();
            shell.NavigateCommand.Execute(ModuleIds.Settings);
            await Task.Delay(1500);
            Save("settings");

            (_window.Width, _window.Height) = (1100, 680);
            foreach (var id in new[] { ModuleIds.Home, ModuleIds.Games, ModuleIds.Overlay, ModuleIds.Widgets, ModuleIds.BlindTest, ModuleIds.Tune, ModuleIds.Care, ModuleIds.Performance, ModuleIds.FrameTest, ModuleIds.Network, ModuleIds.Match, ModuleIds.Changes, ModuleIds.Crashes, ModuleIds.TweakCheck })
            {
                shell.NavigateCommand.Execute(id);
                await Task.Delay(1500);
                Save("small " + id);
            }

            _ = shell.Confirmation.ConfirmAsync("Apply 37 tweaks?", string.Join("\n", Enumerable.Range(1, 37).Select(i => $"• Sample change number {i}")) + "\n\navgstef saves the current values first, checks each change after writing it, and you can undo every tweak here.", "Apply");
            await Task.Delay(700);
            Save("small question");
            shell.Confirmation.CancelCommand.Execute(null);
            (_window.Width, _window.Height) = (1440, 900);
            shell.NavigateCommand.Execute(ModuleIds.Home);
            home.RefreshRate = home.RefreshRates[0];
            await Task.Delay(3000);
            Save("home refresh rate trial");
            await Task.Delay(14000);
            Save("home later");
            SaveScreen("screen");
            var page = Find<ScrollViewer>((DependencyObject)_window.FindName("PageHost")).First();
            page.ScrollToEnd();
            await Task.Delay(1500);
            Save("home lower half");
            page.ScrollToHome();
            _window.MaxWidth = double.PositiveInfinity;
            _window.WindowState = WindowState.Maximized;
            await Task.Delay(3000);
            Save("home maximized");
            shell.SearchQuery = "fan";
            await Task.Delay(900);
            SaveScreen("search");
            shell.SearchQuery = "qwertz";
            await Task.Delay(600);
            SaveScreen("search without a result");
            shell.ClearSearchCommand.Execute(null);
            var settings = _services.GetRequiredService<ISettingsService>();
            foreach (var transparency in new[] { 0, 90, 60 })
            {
                var changed = settings.Current;
                changed.Transparency = transparency;
                await settings.SaveAsync(changed);
                await Task.Delay(1500);
                if (transparency != 60)
                {
                    Save($"home transparency {transparency}");
                }
            }

            _window.WindowState = WindowState.Normal;
            (_window.MaxWidth, _window.Width, _window.Height) = (1440, 1440, 900);
            await Task.Delay(500);
            await CheckRepairsAsync(shell, home);
            await ClickEverythingAsync(shell);
            _services.GetRequiredService<HudConfigStore>().Update(c => c.Overlay.Enabled = false);
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(_folder, "error.txt"), ex.ToString());
        }
    }

    /// <summary>Opens every game of the demo and waits for its video, then asks for some games that Steam does not sell.</summary>
    private async Task FootageAsync(HomeViewModel home)
    {
        var lines = new List<string>();
        foreach (var game in home.Games.ToList())
        {
            home.SelectCommand.Execute(game);
            for (var i = 0; i < 45 && (home.Media.Video is null || FootageView.NowPlaying != home.Media.Video); i++)
            {
                await Task.Delay(1000);
            }

            await Task.Delay(2500);
            Save("home " + game.Name.Replace(":", string.Empty, StringComparison.Ordinal));
            lines.Add($"{game.Name}: plays {home.Media.Video is not null && FootageView.NowPlaying == home.Media.Video}, {home.Media.Source}, cover {home.Media.Cover is not null}, picture {home.Media.Hero is not null}");
        }

        home.SelectCommand.Execute(home.Games[0]);
        var footage = _services.GetRequiredService<FootageService>();
        foreach (var name in new[] { "Hearthstone", "Minecraft for Windows", "Call of Duty: Warzone", "Genshin Impact", "Roblox", "Fall Guys", "Overwatch 2", "Teamfight Tactics", "World of Warcraft" })
        {
            var media = await footage.VideoAsync(new GameInfo("test:" + name, name, GameLauncher.Custom, string.Empty, null, null, null, null));
            lines.Add($"{name}: {media.Source}, {(media.Video is null ? 0 : new FileInfo(media.Video).Length / 1024)} KB, cover {media.Cover is not null}, picture {media.Hero is not null}");
        }

        await File.WriteAllLinesAsync(Path.Combine(_folder, "footage games.txt"), lines);
    }

    /// <summary>Goes through situations that went wrong once and writes down whether they are right now.</summary>
    private async Task CheckRepairsAsync(ShellViewModel shell, HomeViewModel home)
    {
        var lines = _checks;
        var displays = _services.GetRequiredService<IDisplayService>();
        Check("a refresh rate that is not kept goes back", displays.List()[0].CurrentRefreshRate == 60);

        var library = _services.GetRequiredService<GameLibraryViewModel>();
        shell.NavigateCommand.Execute(ModuleIds.Games);
        await Task.Delay(500);
        library.SelectedGame = library.AllGames.First(g => g.Name == "Fortnite");
        library.SearchText = "fort";
        await Task.Delay(500);
        Check("searching keeps the chosen game", library.SelectedGame?.Name == "Fortnite" && library.Games.Count == 1);
        shell.NavigateCommand.Execute(ModuleIds.Home);
        await Task.Delay(500);
        Check("a search on the Games page leaves Home alone", home.Games.Count == library.AllGames.Count);
        library.SearchText = string.Empty;
        await library.RescanCommand.ExecuteAsync(null);
        await Task.Delay(500);
        Check("Home still shows games after a new scan", home.Selected is not null && home.Games.Count == library.AllGames.Count);

        var blind = _services.GetRequiredService<BlindTestViewModel>();
        shell.NavigateCommand.Execute(ModuleIds.BlindTest);
        blind.SelectCommand.Execute(blind.Options.First(o => !o.Definition.RunsInsideApp));
        var run = blind.StartCommand.ExecuteAsync(null);
        await Task.Delay(900);
        blind.StopCommand.Execute(null);
        await run;
        await Task.Delay(4500);
        Check("stopping a blind test between two rounds restores the refresh rate", blind.IsReady && displays.List()[0].CurrentRefreshRate == 60);

        shell.NavigateCommand.Execute(ModuleIds.Home);
        Check("the window has its own icon", _window.Icon is not null);
        Check("the wallpaper shines through the window", Find<GlassBackdrop>(_window).Any(g => g.HasWallpaper));
        await Task.Delay(3000);
        var view = Find<FootageView>(_window).First();
        var before = view.ShownPictures;
        await Task.Delay(2000);
        Check($"the video keeps running ({view.ShownPictures - before} pictures in 2 s)", view.ShownPictures - before > 15);
        Check("nothing failed on the way", _problems.Count == 0);
        await File.WriteAllLinesAsync(Path.Combine(_folder, "checks.txt"), lines);
    }

    /// <summary>
    /// Presses every button, switch and list on every page of the demo, answers questions with Cancel and writes down
    /// what went wrong. Buttons that open a file dialog or another program are left out.
    /// </summary>
    private readonly List<string> _checks = [];

    private void Check(string what, bool right) => _checks.Add($"{(right ? "ok" : "WRONG")}: {what}");

    /// <summary>Performance, FPS test, Network, crosshair and shortcuts with their sample data.</summary>
    private async Task ShowNewPagesAsync(ShellViewModel shell)
    {
        var page = _services.GetRequiredService<PerformanceViewModel>();
        shell.NavigateCommand.Execute(ModuleIds.Performance);
        await Task.Delay(4000);
        Save("performance");
        page.AddProfileCommand.Execute(null);
        await Task.Delay(600);
        page.CoreOffset = 120;
        page.MemoryOffset = 600;
        page.PowerLimit = 105;
        var apply = page.ApplyCommand.ExecuteAsync(null);
        await Task.Delay(700);
        Save("performance question");
        shell.Confirmation.ConfirmCommand.Execute(null);
        await Task.Delay(1500);
        Save("performance test");
        await apply;
        await Task.Delay(800);
        Save("performance passed");
        var store = _services.GetRequiredService<PerformanceConfigStore>();
        Check("tested clocks are saved in the profile", store.Current.Current.Graphics is { Core: 120, Memory: 600, Power: 105 } && store.Current.Trial is null);

        // The question after the PC stopped with an overclock.
        store.Update(c => c.Doubted = new GraphicsTuning { Core = 120, Memory = 600 });
        await Task.Delay(900);
        Save("performance after a crash");
        Check("clocks wait after a crash", page.HasDoubt);
        page.KeepDoubtCommand.Execute(null);
        await Task.Delay(600);
        Check("the answer uses them again", !page.HasDoubt);

        page.Tab = 1;
        page.CurveCommand.Execute("Cool");
        await Task.Delay(3000);
        Save("performance fans");
        Check("the fan follows its curve", _services.GetRequiredService<PerformanceService>().Latest is { WantedFan: > 0 });
        var install = page.InstallDriverCommand.ExecuteAsync(null);
        await Task.Delay(600);
        Save("performance driver question");
        shell.Confirmation.ConfirmCommand.Execute(null);
        await install;
        await Task.Delay(2500);
        page.BoardFans[0].Mode = 3;
        await Task.Delay(1500);
        Find<ScrollViewer>((DependencyObject)_window.FindName("PageHost")).First().ScrollToEnd();
        await Task.Delay(700);
        Save("performance board fans");
        page.Tab = 2;
        await Task.Delay(900);
        Save("performance processor");
        page.Tab = 0;

        var test = _services.GetRequiredService<FrameTestService>();
        shell.NavigateCommand.Execute(ModuleIds.FrameTest);
        await Task.Delay(2500);
        Save("fps test empty");
        test.Seconds = 9;
        for (var run = 0; run < 2; run++)
        {
            test.Start();
            await Task.Delay(5000);
            if (run == 0)
            {
                Save("fps test running");
            }

            while (test.Phase != FrameTestPhase.Idle)
            {
                await Task.Delay(200);
            }
        }

        test.Seconds = 60;
        await Task.Delay(1000);
        Save("fps test result");
        Check($"the FPS test measures about 118 ({test.Last?.Average})", test.Last is { Average: > 110 and < 126 });

        shell.NavigateCommand.Execute(ModuleIds.Network);
        await Task.Delay(4000);
        var network = _services.GetRequiredService<NetworkViewModel>();
        await Task.WhenAny(network.TestDnsCommand.ExecuteAsync(null), Task.Delay(30000));
        await network.Services[1].UseCommand.ExecuteAsync(null);
        await Task.Delay(800);
        Save("network");
        Check("the chosen DNS is in use", network.Services[1].IsActive && !network.Services[0].IsActive);

        shell.NavigateCommand.Execute(ModuleIds.Overlay);
        var overlay = _services.GetRequiredService<OverlayViewModel>();
        overlay.Tab = 1;
        overlay.CrosshairOnlyInGames = false;
        overlay.CrosshairOn = true;
        overlay.CrosshairSize = 10;
        overlay.CrosshairDot = true;
        await Task.Delay(1500);
        Save("crosshair");
        Check("the crosshair is on the screen", _services.GetRequiredService<CrosshairService>().IsShown);
        overlay.CrosshairOn = false;
        overlay.Tab = 2;
        await Task.Delay(900);
        Save("shortcuts");
        overlay.Tab = 0;
        overlay.StyleIndex = 1;
        foreach (var metric in overlay.Metrics.Where(m => m.Name.Contains("FPS", StringComparison.Ordinal)))
        {
            metric.IsOn = true;
        }

        await Task.Delay(2500);
        Save("overlay with fps");
        _services.GetRequiredService<PerformanceService>().Choose("standard");
    }

    /// <summary>Sessions, match check, tweak check, changes and crashes with their sample data.</summary>
    private async Task ShowMemoryAsync(ShellViewModel shell)
    {
        foreach (var (target, name, wait) in new[]
        {
            (ModuleSections.Sessions, "sessions", 1500), (ModuleSections.Boost, "game boost", 1500), (ModuleIds.Match, "match check", 4000), (ModuleIds.Changes, "changes", 1500), (ModuleIds.Crashes, "crashes", 1500),
        })
        {
            shell.NavigateCommand.Execute(target);
            await Task.Delay(300);
            if (target == ModuleIds.Match)
            {
                await _services.GetRequiredService<MatchViewModel>().CheckCommand.ExecuteAsync(null);
            }

            await Task.Delay(wait);
            Save(name);
        }

        var clean = _services.GetRequiredService<CleanMatchService>();
        clean.Toggle();
        Check("a clean match pauses the overlay, the crosshair and the case fans", _services.GetServices<IMatchPausable>().ToList() is { Count: 3 } parts && parts.All(p => p.IsPaused));
        clean.Toggle();
        Check("everything is back after it", _services.GetServices<IMatchPausable>().All(p => !p.IsPaused));

        shell.NavigateCommand.Execute(ModuleIds.TweakCheck);
        await Task.Delay(800);
        await _services.GetRequiredService<TweakCheckViewModel>().ExampleCommand.ExecuteAsync(null);
        await Task.Delay(1200);
        Save("tweak check");
        Check("the example is read line by line", _services.GetRequiredService<TweakCheckViewModel>().Lines.Count == 5);
        await _services.GetRequiredService<TweakCheckViewModel>().PickCommand.ExecuteAsync(null);
        await Task.Delay(1500);
        Check("a checked tweak is chosen in the list", _services.GetRequiredService<OptimizationViewModel>().SelectedCount == 1);
        shell.NavigateCommand.Execute(ModuleIds.Crashes);
        await Task.Delay(800);
        foreach (var more in Find<Expander>((DependencyObject)_window.FindName("PageHost")).Take(1))
        {
            more.IsExpanded = true;
        }

        await Task.Delay(800);
        Save("crashes steps");
    }

    private async Task ClickEverythingAsync(ShellViewModel shell)
    {
        string[] leaveOut = ["Add", "Add a game", "Change", "Choose", "Open", "Export", "Import", "Browse", "Store page", "Show my desktop", "Save as picture", "Copy"];
        var pressed = 0;
        foreach (var id in new[] { ModuleIds.Home, ModuleIds.Games, ModuleIds.Performance, ModuleIds.Tune, ModuleIds.Care, ModuleIds.FrameTest, ModuleIds.Network, ModuleIds.Overlay, ModuleIds.Widgets, ModuleIds.BlindTest, ModuleIds.Settings, ModuleSections.Sessions, ModuleIds.Match, ModuleIds.Changes, ModuleIds.Crashes, ModuleIds.TweakCheck })
        {
            for (var i = 0; i < 120; i++)
            {
                shell.NavigateCommand.Execute(id);
                await Task.Delay(i == 0 ? 1500 : 60);
                var host = (DependencyObject)_window.FindName("PageHost");
                var controls = Find<FrameworkElement>(host).Where(c => c is Button or CheckBox or RadioButton or ComboBox or ListBoxItem && c.IsVisible && c.IsEnabled).ToList();
                if (i >= controls.Count)
                {
                    break;
                }

                var control = controls[i];
                var name = (control as ContentControl)?.Content?.ToString() ?? control.ToString()!;
                if (leaveOut.Any(l => name == l || name.StartsWith(l + " ", StringComparison.Ordinal)) || name.EndsWith('…'))
                {
                    continue;
                }

                _doing = $"{id}: {name}";
                pressed++;
                switch (control)
                {
                    case ComboBox list:
                        list.IsDropDownOpen = true;
                        await Task.Delay(80);
                        list.SelectedIndex = list.Items.Count - 1;
                        list.IsDropDownOpen = false;
                        break;
                    case CheckBox box:
                        box.IsChecked = box.IsChecked != true;
                        await Task.Delay(80);
                        box.IsChecked = box.IsChecked != true;
                        break;
                    case RadioButton choice:
                        choice.IsChecked = true;
                        break;
                    case ListBoxItem item:
                        item.IsSelected = true;
                        break;
                    case Button button when button.Command is { } command:
                        if (command.CanExecute(button.CommandParameter))
                        {
                            command.Execute(button.CommandParameter);
                        }

                        break;
                    case Button button:
                        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        break;
                }

                await Task.Delay(120);
                if (shell.Confirmation.IsOpen)
                {
                    shell.Confirmation.CancelCommand.Execute(null);
                }

                // A new window makes WPF report at once when drawing has stopped, so the cause is named correctly.
                var probe = new Popup { Width = 1, Height = 1, IsOpen = true };
                await Task.Delay(30);
                probe.IsOpen = false;
            }
        }

        shell.SearchQuery = "driver";
        await Task.Delay(500);
        shell.ClearSearchCommand.Execute(null);
        await Task.Delay(3000);
        await File.WriteAllLinesAsync(Path.Combine(_folder, "robot.txt"), _problems.Prepend($"{pressed} controls pressed, {_problems.Count} problems"));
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
