using avgstef.App.ViewModels;
using avgstef.Core.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>Implemented by page view models that need to start or stop work when shown or hidden.</summary>
public interface IPageLifecycle
{
    void OnNavigatedTo();

    void OnNavigatedFrom();
}

/// <summary>Implemented by pages with tabs that other modules can open directly (for example Apps &amp; Updates › Updates).</summary>
public interface IPageWithSections
{
    void ShowSection(string sectionId);

    /// <summary>The part that is shown now, with the name <see cref="ShowSection"/> takes.</summary>
    string? CurrentSection { get; }
}

public interface INavigationService
{
    ModuleDescriptor? CurrentModule { get; }

    object? CurrentPage { get; }

    event EventHandler? Navigated;

    bool NavigateTo(string moduleId);
}

public interface IPageViewModelFactory
{
    object Create(ModuleDescriptor module);
}

public sealed class NavigationService : INavigationService
{
    private readonly IModuleCatalog _catalog;
    private readonly IPageViewModelFactory _factory;
    private readonly ILogger<NavigationService> _logger;

    public NavigationService(IModuleCatalog catalog, IPageViewModelFactory factory, ILogger<NavigationService> logger)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler? Navigated;

    public ModuleDescriptor? CurrentModule { get; private set; }

    public object? CurrentPage { get; private set; }

    public bool NavigateTo(string moduleId)
    {
        ArgumentNullException.ThrowIfNull(moduleId);
        var (name, part) = ModuleSections.Split(moduleId);
        var module = _catalog.Find(name);
        if (module is null)
        {
            _logger.LogWarning("Ignored navigation to unknown module {ModuleId}", moduleId);
            return false;
        }

        var section = part ?? (string.Equals(name, module.Id, StringComparison.OrdinalIgnoreCase) ? null : name);
        if (CurrentModule is not null && string.Equals(CurrentModule.Id, module.Id, StringComparison.OrdinalIgnoreCase))
        {
            if (section is not null)
            {
                (CurrentPage as IPageWithSections)?.ShowSection(section);
                Navigated?.Invoke(this, EventArgs.Empty);
            }

            return true;
        }

        var page = _factory.Create(module);
        if (section is not null)
        {
            (page as IPageWithSections)?.ShowSection(section);
        }

        (CurrentPage as IPageLifecycle)?.OnNavigatedFrom();

        CurrentModule = module;
        CurrentPage = page;
        (page as IPageLifecycle)?.OnNavigatedTo();

        _logger.LogDebug("Navigated to {ModuleId}", module.Id);
        Navigated?.Invoke(this, EventArgs.Empty);
        return true;
    }
}

/// <summary>Maps modules to their page view models. Modules without a page yet get an honest "planned" page.</summary>
public sealed class PageViewModelFactory : IPageViewModelFactory
{
    private readonly IServiceProvider _services;

    public PageViewModelFactory(IServiceProvider services)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
    }

    private Dictionary<string, Func<object>> DemoParts() => new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(GamingTab.Sessions)] = () =>
        {
            var sessions = _services.GetRequiredService<GameSessionsViewModel>();
            sessions.Load();
            return sessions;
        },
        [nameof(GamingTab.Boost)] = _services.GetRequiredService<GameBoostViewModel>,
    };

    public object Create(ModuleDescriptor module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Id switch
        {
            _ when Demo.DemoMode.IsOn && !Demo.Film.IsOn && !ModuleSections.IsPlace(module.Id) && module.Id is not (ModuleIds.Settings or ModuleIds.BlindTest) => new DemoPageViewModel(module.Title, module.Id == ModuleIds.Gaming ? DemoParts() : null),
            ModuleIds.Home => _services.GetRequiredService<HomeViewModel>(),
            ModuleIds.Games => _services.GetRequiredService<GamesViewModel>(),
            ModuleIds.Overlay => _services.GetRequiredService<OverlayViewModel>(),
            ModuleIds.Widgets => _services.GetRequiredService<WidgetsViewModel>(),
            ModuleIds.BlindTest => _services.GetRequiredService<BlindTestViewModel>(),
            ModuleIds.Performance => _services.GetRequiredService<PerformanceViewModel>(),
            ModuleIds.FrameTest => _services.GetRequiredService<FrameTestViewModel>(),
            ModuleIds.Network => _services.GetRequiredService<NetworkViewModel>(),
            ModuleIds.Tune => _services.GetRequiredService<TuneViewModel>(),
            ModuleIds.Care => _services.GetRequiredService<CareViewModel>(),
            ModuleIds.Match => _services.GetRequiredService<MatchViewModel>(),
            ModuleIds.TweakCheck => _services.GetRequiredService<TweakCheckViewModel>(),
            ModuleIds.Crashes => _services.GetRequiredService<CrashesViewModel>(),
            ModuleIds.Changes => _services.GetRequiredService<ChangesViewModel>(),
            ModuleIds.Dashboard => _services.GetRequiredService<DashboardViewModel>(),
            ModuleIds.Settings => _services.GetRequiredService<SettingsViewModel>(),
            ModuleIds.Monitoring => _services.GetRequiredService<HardwareMonitorViewModel>(),
            ModuleIds.Software => _services.GetRequiredService<SoftwareManagerViewModel>(),
            ModuleIds.Optimization => _services.GetRequiredService<OptimizationViewModel>(),
            ModuleIds.Debloat => _services.GetRequiredService<DebloatViewModel>(),
            ModuleIds.Recovery => _services.GetRequiredService<RecoveryViewModel>(),
            ModuleIds.Personalization => _services.GetRequiredService<PersonalizationViewModel>(),
            ModuleIds.Drivers => _services.GetRequiredService<DriversViewModel>(),
            ModuleIds.Gaming => _services.GetRequiredService<GamingViewModel>(),
            ModuleIds.Maintenance => _services.GetRequiredService<MaintenanceViewModel>(),
            _ => new PlannedModuleViewModel(module),
        };
    }
}
