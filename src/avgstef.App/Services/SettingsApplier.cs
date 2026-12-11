using avgstef.Core.Configuration;
using avgstef.Infrastructure.Logging;

namespace avgstef.App.Services;

/// <summary>Shows appearance changes immediately, before they are saved.</summary>
public interface IAppearancePreview
{
    void Preview(AppSettings settings);
}

/// <summary>Applies saved settings to the running application: theme, motion, log level and refresh rate.</summary>
public sealed class SettingsApplier : IAppearancePreview
{
    private readonly ISettingsService _settings;
    private readonly ThemeService _theme;
    private readonly LogLevelSwitch _levelSwitch;
    private readonly LiveMonitorService _monitor;
    private readonly IUiDispatcher _dispatcher;
    private readonly IStartupRegistration? _startup;
    private bool? _appliedStartup;
    private bool _attached;
    private AppSettings? _appliedLook;

    public SettingsApplier(
        ISettingsService settings,
        ThemeService theme,
        LogLevelSwitch levelSwitch,
        LiveMonitorService monitor,
        IUiDispatcher dispatcher,
        IStartupRegistration? startup = null)
    {
        _startup = startup;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _levelSwitch = levelSwitch ?? throw new ArgumentNullException(nameof(levelSwitch));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public void ApplyCurrent() => Apply(_settings.Current);

    /// <summary>Re-applies settings whenever they are saved.</summary>
    public void Attach()
    {
        if (_attached)
        {
            return;
        }

        _attached = true;
        _settings.SettingsChanged += (_, saved) => _dispatcher.Post(() => Apply(saved));
    }

    public void Preview(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ApplyLook(settings);
    }

    private void Apply(AppSettings settings)
    {
        ApplyLook(settings);
        _levelSwitch.MinimumLevel = LogLevelSwitch.FromDiagnosticLevel(settings.MinimumLogLevel);
        _monitor.UpdateInterval(TimeSpan.FromSeconds(settings.MonitoringRefreshSeconds));
        if (_startup is not null && _appliedStartup != settings.StartWithWindows)
        {
            // Also runs once at launch, so a moved avgstef.exe updates its own startup entry.
            _startup.Sync(settings.StartWithWindows);
            _appliedStartup = settings.StartWithWindows;
        }
    }

    /// <summary>Replacing theme resources redraws the whole window, so it only happens when the look really changed.</summary>
    private void ApplyLook(AppSettings settings)
    {
        if (_appliedLook is not null && _appliedLook.HasSameAppearance(settings))
        {
            return;
        }

        _theme.Apply(settings);
        _appliedLook = settings.Clone();
    }
}
