using avgstef.Core.Hud;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using avgstef.App.Composition;
using avgstef.App.Demo;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Logging;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace avgstef.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private JsonLinesFileLoggerProvider? _fileLogger;
    private ILogger<App>? _logger;
    private INotificationService? _notifications;
    private SingleInstance? _instance;
    private readonly SplashScreen? _splash;
#if TOURS
    private CaptureTour? _capture;

    /// <summary>A tour counts errors itself and must not start again.</summary>
    private bool IsOnTour => _capture is not null;
#else
    private const bool IsOnTour = false;
#endif

    /// <summary>Draw without the graphics card.</summary>
    private const string SafeDrawingArgument = "--safe-drawing";

    /// <summary>UCEERR_RENDERTHREADFAILURE: the part of WPF that draws has stopped for good.</summary>
    private const int DrawingStopped = unchecked((int)0x88980406);

    /// <summary>This avgstef was started by one that ran into too many errors.</summary>
    private const string StartedAgainArgument = "--started-again";

    private readonly CrashPolicy _crashes = new();
    private readonly System.Diagnostics.Stopwatch _sinceStart = System.Diagnostics.Stopwatch.StartNew();
    private bool _startedAgain;
    private bool _safeDrawing;

    public App()
    {
        var arguments = Environment.GetCommandLineArgs();
        if (arguments.Contains(PerformanceGuard.Argument, StringComparer.OrdinalIgnoreCase))
        {
            // This copy only waits for the real avgstef to end and then puts the hardware back; it has no window.
            PerformanceGuard.Run(arguments);
            Environment.Exit(0);
        }

        if (arguments.Contains(WindowsIntegration.Startup.ElevatedStartTask.Argument, StringComparer.OrdinalIgnoreCase))
        {
            // This copy was given administrator rights for one job: the start with Windows.
            try
            {
                StartupRegistration.Change(arguments);
                Environment.Exit(0);
            }
            catch (Exception ex) when (WindowsIntegration.Startup.ElevatedStartTask.IsTaskError(ex))
            {
                Console.Error.WriteLine(ex.Message);
                Environment.Exit(1);
            }
        }

        if (arguments.Contains(UndoEverything.Argument, StringComparer.OrdinalIgnoreCase))
        {
            // The uninstaller asks for this before it removes avgstef.
            Environment.Exit(UndoEverything.Run(arguments));
        }

        _splash = new SplashScreen("Assets/splash.png");
        _splash.Show(autoClose: true);
    }

    /// <summary>
    /// For messages before the window is there. Windows hangs such a message on the picture that shows while avgstef starts,
    /// and takes it away together with the picture, before anybody can read it. So the picture goes first.
    /// </summary>
    private void SayBeforeTheWindow(string text, MessageBoxImage image)
    {
        _splash?.Close(TimeSpan.Zero);
        MessageBox.Show(text, AppInfo.ProductName, MessageBoxButton.OK, image);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _safeDrawing = e.Args.Contains(SafeDrawingArgument, StringComparer.OrdinalIgnoreCase);
        _startedAgain = e.Args.Contains(StartedAgainArgument, StringComparer.OrdinalIgnoreCase);
        if (_safeDrawing)
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }

        WindowEffects.SetIdentity("avgstef.ControlCenter");

        var isDemo = e.Args.Contains(DemoMode.Argument, StringComparer.OrdinalIgnoreCase);
#if TOURS
        var filmFolder = FilmTour.FolderFrom(e.Args);
        Film.IsOn = filmFolder is not null;
        Film.Slower = Film.IsOn && double.TryParse(Environment.GetEnvironmentVariable("AVGSTEF_FILM_SLOWER"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var slower) ? Math.Clamp(slower, 1, 60) : 1;
        var captureFolder = CaptureTour.FolderFrom(e.Args);
        isDemo |= Film.IsOn || (captureFolder is not null && !CaptureTour.IsReal(e.Args));
#endif
        if (isDemo)
        {
            DemoMode.TurnOn();
        }

        _instance = SingleInstance.Claim(DemoMode.IsOn ? "avgstef.demo" : "avgstef", takesOver: e.Args.Contains(SingleInstance.TakeOverArgument, StringComparer.OrdinalIgnoreCase),
            notAllowed: () => SayBeforeTheWindow("avgstef is already running with another Windows account. Its icon is in the notification area; close it there first.", MessageBoxImage.Information));
        if (_instance is null)
        {
            Shutdown();
            return;
        }

        AppPaths? paths = null;
        try
        {
            // The demo keeps to its own temporary folder, so it never touches real settings.
            paths = DemoMode.IsOn ? AppPaths.ForRoot(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "avgstef demo")) : new AppPaths();
            paths.EnsureDirectoriesExist();

            var levelSwitch = new LogLevelSwitch();
            _fileLogger = new JsonLinesFileLoggerProvider(paths.LogDirectory, levelSwitch, TimeProvider.System);
            _services = ServiceRegistration.Build(paths, levelSwitch, _fileLogger, Dispatcher);
            _logger = _services.GetRequiredService<ILogger<App>>();
            _notifications = _services.GetRequiredService<INotificationService>();
            RegisterGlobalExceptionHandlers();
            DamagedFiles.Found += copy => _notifications.Post(NotificationSeverity.Warning, "A settings file could not be read",
                $"avgstef uses the normal values instead. The old file was kept as {System.IO.Path.GetFileName(copy)}.");

            _logger.LogInformation(
                "{Product} {Version} starting on {OsDescription} ({Runtime})",
                AppInfo.ProductName, AppInfo.Version, RuntimeInformation.OSDescription, AppInfo.RuntimeDescription);

            var settingsService = _services.GetRequiredService<ISettingsService>();
            var loadResult = await settingsService.LoadAsync();
            if (loadResult.Outcome == SettingsLoadOutcome.CreatedDefaults && !DemoMode.IsOn && SetupChoices.Apply(settingsService.Current, SetupChoices.Read))
            {
                await settingsService.UpdateAsync(s => SetupChoices.Apply(s, SetupChoices.Read));
            }

            var settings = settingsService.Current;
            if (!settings.StartWithWindows && !DemoMode.IsOn && e.Args.Contains(IStartupRegistration.AutostartArgument, StringComparer.OrdinalIgnoreCase))
            {
                _logger.LogInformation("Started by Windows although that is turned off; avgstef closes again");
                Shutdown();
                return;
            }

            var applier = _services.GetRequiredService<SettingsApplier>();
            applier.ApplyCurrent();
            applier.Attach();

            LogFileMaintenance.DeleteExpiredLogs(paths.LogDirectory, settings.LogRetentionDays, DateTimeOffset.Now, _logger);

            _services.GetRequiredService<LiveMonitorService>().Start(Film.Time(TimeSpan.FromSeconds(settings.MonitoringRefreshSeconds)));
            if (DemoMode.IsOn)
            {
                DemoGames.AddSessions(_services.GetRequiredService<GameSessionStore>(), Film.IsOn ? Film.Now : DateTimeOffset.Now);
            }
            else
            {
                _services.GetRequiredService<AlertService>().Start();
                _services.GetRequiredService<UpdateCenterService>().Start();
                _services.GetRequiredService<AppUpdateService>().Start();
                _services.GetRequiredService<MaintenanceReminderService>().Start();
            }

#if TOURS
            if (filmFolder is not null)
            {
                await ShowcaseTour.PrepareAsync(_services);
            }

#endif
            // Game detection, Game Boost and session reports (also restores anything an interrupted boost changed).
            _ = StartGamingAsync(_services.GetRequiredService<GameBoostService>());

            var shell = _services.GetRequiredService<ShellViewModel>();
            var window = _services.GetRequiredService<MainWindow>();
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;

            shell.Initialize();
            if (settings.StartWithWindows && settings.StartMinimized && e.Args.Contains(IStartupRegistration.AutostartArgument, StringComparer.OrdinalIgnoreCase))
            {
                window.WindowState = WindowState.Minimized;
            }

            window.Show();

            var tray = _services.GetRequiredService<TrayService>();
            tray.OpenRequested += (_, _) => window.Reopen();
            tray.ExitRequested += (_, _) => window.Exit();
            tray.Start();
            _instance.OpenRequested += (_, _) => Dispatcher.BeginInvoke(window.Reopen);
            var footage = _services.GetRequiredService<FootageService>();
            Views.FootageView.VideoFailed += (_, path) => Dispatcher.BeginInvoke(() => footage.ReportBroken(path));
            _services.GetRequiredService<GameProfileService>().Start();
            _services.GetRequiredService<SessionMemory>().Start();
            _services.GetRequiredService<TrialService>().Start();
            var overlay = _services.GetRequiredService<OverlayService>();
            overlay.Start();
            var crosshair = _services.GetRequiredService<CrosshairService>();
            crosshair.Start();
            var performance = _services.GetRequiredService<PerformanceService>();
            var widgetData = _services.GetRequiredService<WidgetData>();
            _services.GetRequiredService<ShortcutCenter>().Start(new Dictionary<HotkeyAction, Action>
            {
                [HotkeyAction.Overlay] = overlay.Toggle,
                [HotkeyAction.Crosshair] = crosshair.Toggle,
                [HotkeyAction.Boost] = () => widgetData.BoostOn = !widgetData.BoostOn,
                [HotkeyAction.NextProfile] = () => performance.Next(),
                [HotkeyAction.FrameTest] = _services.GetRequiredService<FrameTestService>().Toggle,
                [HotkeyAction.Open] = window.Reopen,
            });
            _services.GetRequiredService<CleanMatchService>().Start();
            _ = StartPerformanceAsync(performance);
            _services.GetRequiredService<WidgetService>().Start();

#if TOURS
            if (filmFolder is not null)
            {
                if (Environment.GetEnvironmentVariable("AVGSTEF_SHOW") is { Length: > 0 } scene)
                {
                    await new ShowcaseTour(filmFolder, window, _services).RunAsync(scene);
                }
                else
                {
                    await new FilmTour(filmFolder, window, _services).RunAsync();
                }

                window.Exit();
                return;
            }

            if (captureFolder is not null)
            {
                _capture = new CaptureTour(captureFolder, window, _services);
                await (DemoMode.IsOn ? _capture.RunAsync() : _capture.RunRealAsync());
                window.Exit();
                return;
            }

#endif
            ReportStartupState(loadResult);
        }
        catch (Exception ex)
        {
            _logger?.LogCritical(ex, "avgstef failed to start");
            var logHint = paths is null ? string.Empty : $"\n\nDiagnostic logs: {paths.LogDirectory}";
            SayBeforeTheWindow($"avgstef could not start.\n\n{ex.Message}{logHint}", MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task StartPerformanceAsync(PerformanceService performance)
    {
        try
        {
            await performance.StartAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger?.LogError(ex, "The performance profile could not be used");
        }
    }

    private async Task StartGamingAsync(GameBoostService boost)
    {
        try
        {
            await boost.StartAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger?.LogError(ex, "Game detection could not start");
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _services?.GetService<PerformanceService>()?.WindowsEnds();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger?.LogInformation("avgstef exiting with code {ExitCode}", e.ApplicationExitCode);
        _services?.Dispose();
        _fileLogger?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled exception on the UI thread");
        if (e.Exception.HResult == DrawingStopped && !IsOnTour)
        {
            StartAgain(drawingStopped: true);
        }

        e.Handled = true;
        if (_crashes.Decide(e.Exception, DateTimeOffset.Now) == CrashPolicy.Step.StartAgain && !IsOnTour)
        {
            _logger?.LogCritical("avgstef cannot rely on itself any more and starts again");
            if (_startedAgain && _sinceStart.Elapsed < TimeSpan.FromMinutes(5))
            {
                // It happened again right after a new start, so another one would not help.
                PutHardwareBack();
                MessageBox.Show(
                    "avgstef keeps running into the same problem, so it closed. Your fans and clocks are back to normal.\n\nStart it again and create a report under Settings, Logging. Reinstalling avgstef keeps your settings.",
                    AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
                Environment.Exit(4);
            }

            StartAgain(drawingStopped: false);
        }

        // One error in one place: every system change is transactional (backup, write, verify, roll back), so going on is safe.
        _notifications?.Post(
            NotificationSeverity.Error,
            "Something went wrong",
            $"{PlainError.Explain(e.Exception)} If it happens again, create a report under Settings, Logging.");
    }

    private void PutHardwareBack()
    {
        try
        {
            _services?.Dispose();
            _fileLogger?.Dispose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The watchdog puts fans and clocks back when avgstef could not.
        }
    }

    /// <summary>
    /// Closes everything properly and starts avgstef again. When Windows gave up drawing this window, for example because the
    /// graphics driver crashed, the new one draws without the graphics card, because WPF cannot recover from that.
    /// </summary>
    private void StartAgain(bool drawingStopped)
    {
        // Drawing without the graphics card is the last thing to try, so when that stops as well avgstef only closes.
        var again = !(drawingStopped && _safeDrawing) && Environment.ProcessPath is not null;
        try
        {
            PutHardwareBack();
            _instance?.Dispose();
            if (again)
            {
                var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                start.ArgumentList.Add(StartedAgainArgument);
                start.ArgumentList.Add(SingleInstance.TakeOverArgument);
                if (drawingStopped || _safeDrawing)
                {
                    start.ArgumentList.Add(SafeDrawingArgument);
                }

                if (DemoMode.IsOn)
                {
                    start.ArgumentList.Add(DemoMode.Argument);
                }

                System.Diagnostics.Process.Start(start)?.Dispose();
            }
        }
        finally
        {
            Environment.Exit(3);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unobserved background task exception");
        _notifications?.Post(
            NotificationSeverity.Error,
            "A background task failed",
            $"{PlainError.Explain(e.Exception)} The rest of avgstef keeps working.");
        e.SetObserved();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _logger?.LogCritical(e.ExceptionObject as Exception, "Fatal unhandled exception (terminating: {IsTerminating})", e.IsTerminating);
        _fileLogger?.Dispose();
    }

    private void ReportStartupState(SettingsLoadResult loadResult)
    {
        if (_services is null || _notifications is null)
        {
            return;
        }

        var activity = _services.GetRequiredService<IActivityLog>();
        var systemInfo = _services.GetRequiredService<ISystemInfoProvider>();
        var settings = _services.GetRequiredService<ISettingsService>();

        activity.Record(ActivitySeverity.Success, "avgstef started", $"Version {AppInfo.Version}");

        switch (loadResult.Outcome)
        {
            case SettingsLoadOutcome.CreatedDefaults:
                activity.Record(ActivitySeverity.Info, "Created default settings", settings.SettingsFilePath);
                _notifications.Post(NotificationSeverity.Info, "Welcome to avgstef",
                    "avgstef never changes your system without asking first, and every change can be undone. It fetches pictures of your games from Steam and the Microsoft Store; Settings lists everything that leaves this PC, with a switch for each.");
                break;
            case SettingsLoadOutcome.LoadedWithCorrections:
                _notifications.Post(NotificationSeverity.Warning, "Some settings were corrected",
                    string.Join(" ", loadResult.Issues));
                break;
            case SettingsLoadOutcome.RecoveredFromCorruptFile:
                _notifications.Post(NotificationSeverity.Warning, "Settings were reset",
                    $"settings.json could not be read and was backed up to {loadResult.BackupPath}. Defaults are in use.");
                break;
            case SettingsLoadOutcome.UsingDefaultsFileUnreadable:
                _notifications.Post(NotificationSeverity.Error, "Settings could not be loaded",
                    $"{string.Join(" ", loadResult.Issues)} Defaults are in use and changes may not be saved.");
                break;
        }

        var compatibility = WindowsCompatibility.Assess(systemInfo.GetOperatingSystem());
        if (compatibility.Level == CompatibilityLevel.Unsupported)
        {
            _notifications.Post(NotificationSeverity.Warning, "Compatibility notice", compatibility.Summary);
        }
        else if (compatibility.Level == CompatibilityLevel.Limited && loadResult.Outcome == SettingsLoadOutcome.CreatedDefaults)
        {
            // Nothing is wrong, so once is enough.
            _notifications.Post(NotificationSeverity.Info, "avgstef on Windows 10", compatibility.Summary);
        }

        if (!systemInfo.IsProcessElevated())
        {
            activity.Record(ActivitySeverity.Info, "Running with standard user rights",
                "avgstef never elevates silently; pages that need administrator rights offer to restart as administrator.");
        }
    }
}
