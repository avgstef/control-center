using System.Net.Http;
using System.Windows.Threading;
using avgstef.App.Demo;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Modules;
using avgstef.Core.Notifications;
using avgstef.Core.SystemInfo;
using avgstef.Infrastructure.Activity;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Logging;
using avgstef.Infrastructure.Notifications;
using avgstef.Infrastructure.Networking;
using avgstef.Infrastructure.Persistence;
using avgstef.Infrastructure.Software;
using avgstef.Core.Software;
using avgstef.WindowsIntegration.Software;
using avgstef.Modules;
using avgstef.Modules.Changes;
using avgstef.Modules.Crashes;
using avgstef.Modules.Debloat;
using avgstef.Modules.Optimization;
using avgstef.Core.Debloat;
using avgstef.Core.Optimization;
using avgstef.WindowsIntegration.RegistryAccess;
using avgstef.WindowsIntegration.Optimization;
using avgstef.WindowsIntegration.Gaming;
using avgstef.Modules.Gaming;
using avgstef.Core.Gaming;
using avgstef.WindowsIntegration.Recovery;
using avgstef.Modules.Recovery;
using avgstef.Core.Recovery;
using avgstef.WindowsIntegration.Shell;
using avgstef.WindowsIntegration.Sound;
using avgstef.WindowsIntegration.SystemInfo;
using avgstef.Core.Performance;
using avgstef.WindowsIntegration.Performance;
using avgstef.Core.Personalization;
using avgstef.Core.Drivers;
using avgstef.Core.Updates;
using avgstef.Core.Monitoring;
using avgstef.Core.Maintenance;
using avgstef.Modules.Personalization;
using avgstef.Modules.Maintenance;
using avgstef.WindowsIntegration.Personalization;
using avgstef.WindowsIntegration.Drivers;
using avgstef.WindowsIntegration.Updates;
using avgstef.WindowsIntegration.Maintenance;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Composition;

/// <summary>The application's composition root: every service, view model and window is registered here.</summary>
public static class ServiceRegistration
{
    public static ServiceProvider Build(
        IAppPaths paths,
        LogLevelSwitch levelSwitch,
        ILoggerProvider fileLoggerProvider,
        Dispatcher dispatcher,
        bool includeWindows = true)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(levelSwitch);
        ArgumentNullException.ThrowIfNull(fileLoggerProvider);
        ArgumentNullException.ThrowIfNull(dispatcher);

        var services = new ServiceCollection();

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            // The file provider applies the user's level through LogLevelSwitch; let everything through to it.
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddProvider(fileLoggerProvider);
        });

        // Infrastructure
        services.AddSingleton(Film.IsOn ? new FilmTime() : TimeProvider.System);
        services.AddSingleton(paths);
        services.AddSingleton(levelSwitch);
        services.AddSingleton<IUiDispatcher>(new WpfUiDispatcher(dispatcher));
        services.AddSingleton<ISettingsService, JsonSettingsService>();
        services.AddSingleton<IActivityLog, InMemoryActivityLog>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IModuleCatalog, ModuleCatalog>(_ => new ModuleCatalog());
        services.AddSingleton<IOperationHistoryStore, SqliteOperationHistoryStore>();
        services.AddSingleton<SqliteChangeJournal>();
        services.AddSingleton(_ =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("avgstef/" + AppInfo.Version.Split('-')[0]);
            return http;
        });
        services.AddSingleton(_ => new CheckedDownloads(CheckedDownloads.CreateHandler(), "avgstef/" + AppInfo.Version.Split('-')[0]));
        services.AddSingleton<IAppIconProvider, WebAppIconProvider>();
        services.AddSingleton<ITweakBackupStore>(sp => sp.GetRequiredService<SqliteChangeJournal>());
        services.AddSingleton<IAppRemovalStore>(sp => sp.GetRequiredService<SqliteChangeJournal>());

        // Windows integration
        services.AddSingleton<ISystemInfoProvider, WindowsSystemInfoProvider>();
        services.AddSingleton<IPerformanceSource, WindowsPerformanceSource>();
        services.AddSingleton<IShellLauncher, WindowsShellLauncher>();
        services.AddSingleton<IHardwareInventoryProvider, WindowsHardwareInventoryProvider>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IWinGetClient>(sp => new WinGetClient(sp.GetRequiredService<IProcessRunner>(), WinGetLocation.Find, sp.GetRequiredService<ILogger<WinGetClient>>()));
        services.AddSingleton<IRegistryAccess, WindowsRegistryAccess>();
        services.AddSingleton<ISystemActionRunner, WindowsSystemActionRunner>();
        services.AddSingleton<IExpertToolRunner, WindowsExpertTools>();
        services.AddSingleton<IAppxManager, PowerShellAppxManager>();
        services.AddSingleton<IRestorePointService, WmiRestorePointService>();
        services.AddSingleton<IWallpaperService, WindowsWallpaperService>();
        services.AddSingleton<ISettingsBroadcaster, WindowsSettingsBroadcaster>();
        services.AddSingleton<IDriverInventory, WmiDriverInventory>();
        services.AddSingleton<IWindowsUpdateClient, ComWindowsUpdateClient>();
        services.AddSingleton<IGpuLoadSource, WmiGpuLoadSource>();
        services.AddSingleton<IRecycleBin, WindowsRecycleBin>();
        services.AddSingleton<IProcessInspector, ProcessInspector>();
        services.AddSingleton<ISafeDelete, WindowsSafeDelete>();
        services.AddSingleton<IStartupManager, WindowsStartupManager>();
        services.AddSingleton<IRunningProcesses, WindowsRunningProcesses>();
        services.AddSingleton<IPowerPlanSwitcher, WindowsPowerPlans>();
        services.AddSingleton<IGpuTemperatureSource, NvmlGpuTemperature>();
        services.AddSingleton<IGamepadReader, XInputGamepadReader>();
        if (DemoMode.IsOn)
        {
            services.AddSingleton<IDisplayService, DemoDisplayService>();
            services.AddSingleton<IStartupRegistration, DemoStartupRegistration>();
            services.AddSingleton<IPowerModeSwitcher, DemoPowerMode>();
            services.AddSingleton<IGraphicsCard, DemoGraphicsCard>();
            services.AddSingleton<IMotherboardFans, DemoMotherboardFans>();
            services.AddSingleton<IGraphicsStress, DemoStress>();
            services.AddSingleton<IProcessorPower, DemoProcessorPower>();
            services.AddSingleton<ISystemTrace, DemoTrace>();
            services.AddSingleton<IDnsSwitcher, DemoDns>();
            if (Film.IsOn)
            {
                var readings = new FilmReadings();
                services.AddSingleton<IPerformanceSource>(readings);
                services.AddSingleton<IGpuLoadSource>(readings);
                services.AddSingleton<IGpuTemperatureSource>(readings);
            }
        }
        else
        {
            services.AddSingleton<IDisplayService, WindowsDisplayService>();
            services.AddSingleton<IStartupRegistration, StartupRegistration>();
            services.AddSingleton<IPowerModeSwitcher, WindowsPowerMode>();
            services.AddSingleton<IGraphicsCard, WindowsGraphicsCard>();
            services.AddSingleton<IMotherboardFans, MotherboardFans>();
            services.AddSingleton<IGraphicsStress>(sp => new GraphicsStress(sp.GetRequiredService<ILogger<GraphicsStress>>()));
            services.AddSingleton<IProcessorPower, ProcessorPower>();
            services.AddSingleton<ISystemTrace, SystemTrace>();
            services.AddSingleton<IDnsSwitcher, WindowsDnsSwitcher>();
        }

        // Feature modules
        services.AddSingleton<TweakEngine>();
        services.AddSingleton<DebloatService>();
        services.AddSingleton<RecoveryService>();
        services.AddSingleton<PersonalizationService>();
        services.AddSingleton<IGameLibraryScanner>(sp => DemoMode.IsOn ? new DemoLibraryScanner() : new GameLibraryScanner(sp.GetRequiredService<IRegistryAccess>(), sp.GetRequiredService<ILogger<GameLibraryScanner>>()));
        services.AddSingleton<IGameSettingsStore, GameSettingsService>();
        services.AddSingleton<INetworkProbe, NetworkProbe>();
        services.AddSingleton<GamingConfigStore>();
        services.AddSingleton<GameSessionStore>();
        services.AddSingleton<HudConfigStore>();
        services.AddSingleton<PerformanceConfigStore>();
        services.AddSingleton<FrameRunStore>();
        services.AddSingleton<DnsBackupStore>();
        services.AddSingleton<BoostStateStore>();
        services.AddSingleton(sp => new CleanupService(
            CleanupRules.ForWindows(),
            sp.GetRequiredService<IProcessInspector>(),
            sp.GetRequiredService<ISafeDelete>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<CleanupService>>()));

        // Application services
        services.AddSingleton<AppearanceState>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<LiveMonitorService>();
        services.AddSingleton<InventoryService>();
        services.AddSingleton<SoftwareQueueService>();
        services.AddSingleton<ConfirmationService>();
        services.AddSingleton<IElevationService, ElevationService>();
        services.AddSingleton<ChangeSafetyService>();
        services.AddSingleton<IFileDialogService, FileDialogService>();
        services.AddSingleton<IProcessLoad, ProcessLoad>();
        services.AddSingleton<AlertService>();
        services.AddSingleton<UpdateCenterService>();
        services.AddSingleton<MaintenanceReminderService>();
        services.AddSingleton<GameBoostService>();
        services.AddSingleton<IGameSessionState>(sp => sp.GetRequiredService<GameBoostService>());
        services.AddSingleton<IConfirmationService>(sp => sp.GetRequiredService<ConfirmationService>());
        services.AddSingleton<FootageService>();
        services.AddSingleton<GameProfileService>();
        services.AddSingleton<SessionMemory>();
        services.AddSingleton<SpeedFactsReader>();
        services.AddSingleton<ChangeHistoryStore>();
        services.AddSingleton<ChangeLedger>();
        services.AddSingleton<TrialService>();
        services.AddSingleton<CrashService>();
        services.AddSingleton<MatchFactsReader>();
        services.AddSingleton<IMicrophone, Microphone>();
        services.AddSingleton<IMatchPausable>(sp => sp.GetRequiredService<OverlayService>());
        services.AddSingleton<IMatchPausable>(sp => sp.GetRequiredService<CrosshairService>());
        services.AddSingleton<IMatchPausable>(sp => sp.GetRequiredService<PerformanceService>());
        services.AddSingleton<CleanMatchService>();
        services.AddSingleton<AppUsageService>();
        services.AddSingleton<FrameService>();
        services.AddSingleton<MetricsHub>();
        services.AddSingleton<PerformanceService>();
        services.AddSingleton<FrameTestService>();
        services.AddSingleton<TrafficService>();
        services.AddSingleton<HotkeyService>();
        services.AddSingleton<ShortcutCenter>();
        services.AddSingleton<CrosshairService>();
        services.AddSingleton<OverlayService>();
        services.AddSingleton<WidgetData>();
        services.AddSingleton<WidgetService>();
        services.AddSingleton<BlindTestService>();
        services.AddSingleton<TrayService>();
        services.AddSingleton<SettingsApplier>();
        services.AddSingleton<IAppearancePreview>(sp => sp.GetRequiredService<SettingsApplier>());
        services.AddSingleton<IPageViewModelFactory, PageViewModelFactory>();
        services.AddSingleton<INavigationService, NavigationService>();

        // View models
        services.AddSingleton<NotificationCenterViewModel>();
        services.AddSingleton(sp =>
        {
            var find = new FindAnything(sp.GetRequiredService<IModuleCatalog>(), sp.GetRequiredService<INavigationService>(), () => FindAnything.FromApp(
                sp.GetRequiredService<GamesViewModel>(), sp.GetRequiredService<PerformanceService>(), sp.GetRequiredService<PerformanceConfigStore>(), sp.GetRequiredService<GamingConfigStore>(),
                sp.GetRequiredService<HudConfigStore>(), sp.GetRequiredService<IPowerModeSwitcher>(), sp.GetRequiredService<INavigationService>()));
            find.TweakChosen += (_, tweak) => sp.GetRequiredService<OptimizationViewModel>().Show(tweak);
            return find;
        });
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<HomeViewModel>();
        services.AddSingleton<GamesViewModel>();
        services.AddSingleton<OverlayViewModel>();
        services.AddSingleton<WidgetsViewModel>();
        services.AddSingleton<BlindTestViewModel>();
        services.AddSingleton<PerformanceViewModel>();
        services.AddSingleton<FrameTestViewModel>();
        services.AddSingleton<NetworkViewModel>();
        services.AddSingleton<TuneViewModel>();
        services.AddSingleton<CareViewModel>();
        services.AddSingleton<ChangesViewModel>();
        services.AddSingleton<CrashesViewModel>();
        services.AddSingleton<TweakCheckViewModel>();
        services.AddSingleton<MatchViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<HardwareMonitorViewModel>();
        services.AddSingleton<SoftwareManagerViewModel>();
        services.AddSingleton<OptimizationViewModel>();
        services.AddSingleton<DebloatViewModel>();
        services.AddSingleton<RecoveryViewModel>();
        services.AddSingleton<PersonalizationViewModel>();
        services.AddSingleton<DriversViewModel>();
        services.AddSingleton<UpdateCenterViewModel>();
        services.AddSingleton<MaintenanceViewModel>();
        services.AddSingleton<GameLibraryViewModel>();
        services.AddSingleton<GameBoostViewModel>();
        services.AddSingleton<DisplayCheckViewModel>();
        services.AddSingleton<NetworkTestViewModel>();
        services.AddSingleton<InputTestViewModel>();
        services.AddSingleton<GameCleanupViewModel>();
        services.AddSingleton<ElevatedStartViewModel>();
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<AppUpdateService>(sp));
        services.AddSingleton<ProblemReportService>();
        services.AddSingleton<GameSessionsViewModel>();
        // The Gaming page has its own tweak list (gaming categories only), separate from the Optimization page's.
        services.AddSingleton(sp => new GamingTweaksViewModel(ActivatorUtilities.CreateInstance<OptimizationViewModel>(sp)));
        services.AddSingleton<GamingViewModel>();

#if TOURS
        if (Film.IsOn)
        {
            FilmPc.Register(services);
        }

#endif
        if (includeWindows)
        {
            services.AddSingleton<MainWindow>();
        }

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }
}
