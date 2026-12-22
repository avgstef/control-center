using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.Core.Drivers;
using avgstef.Core.Formatting;
using avgstef.Core.Maintenance;
using avgstef.Core.Modules;
using avgstef.Core.Optimization;
using avgstef.Modules.Maintenance;
using avgstef.Modules.Optimization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

/// <summary>A link from a place to one of its detail pages.</summary>
public sealed class ModuleLink(ModuleDescriptor module, IRelayCommand open)
{
    public string Title => module.Title;

    public string Summary => module.Summary;

    public string IconKey => module.IconKey;

    public IRelayCommand OpenCommand { get; } = open;

    public static IReadOnlyList<ModuleLink> For(IEnumerable<string> ids, IModuleCatalog catalog, INavigationService navigation)
        => ids.Select(catalog.Find).OfType<ModuleDescriptor>().Select(m => new ModuleLink(m, new RelayCommand(() => navigation.NavigateTo(m.Id)))).ToList();
}

/// <summary>
/// The Tune page: four levels, the exact changes each one makes on this PC, and one button that asks before applying.
/// It works on the same tweaks as the Optimization page, with the same backup, check and undo.
/// </summary>
public sealed class TuneViewModel : ObservableObject, IPageLifecycle
{
    private static readonly TweakPreset[] Presets = [TweakPreset.PowerSaver, TweakPreset.Balanced, TweakPreset.Gaming, TweakPreset.ExtremePerformance];

    private readonly OptimizationViewModel _optimization;
    private int _level = 2;
    private string? _message;

    public TuneViewModel(OptimizationViewModel optimization, IModuleCatalog catalog, INavigationService navigation)
    {
        _optimization = optimization ?? throw new ArgumentNullException(nameof(optimization));
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(navigation);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => _optimization.SelectedCount > 0 && !_optimization.IsBusy);
        RestartAsAdminCommand = _optimization.RestartAsAdminCommand;
        Links = ModuleLink.For(ModuleSections.TuneModules, catalog, navigation);
        _optimization.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(OptimizationViewModel.SelectedCount) or nameof(OptimizationViewModel.IsBusy))
            {
                OnPropertyChanged(nameof(CountText));
                OnPropertyChanged(nameof(ApplyText));
                ApplyCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public IReadOnlyList<string> LevelNames { get; } = ["Eco", "Balanced", "Gaming", "Extreme"];

    public IReadOnlyList<ModuleLink> Links { get; }

    public ObservableCollection<TweakItemViewModel> Tweaks { get; } = [];

    public IAsyncRelayCommand ApplyCommand { get; }

    public IAsyncRelayCommand RestartAsAdminCommand { get; }

    public int Level
    {
        get => _level;
        set
        {
            if (SetProperty(ref _level, Math.Clamp(value, 0, Presets.Length - 1)))
            {
                Show();
            }
        }
    }

    public string LevelName => LevelNames[_level];

    public string LevelText => _level switch
    {
        0 => "Cool, silent and easy on the battery.",
        1 => "Safe changes for everyday use.",
        2 => "Steadier frames and sharper input.",
        _ => "Everything on. More heat, more noise.",
    };

    public string CountText => _optimization.SelectedCount switch
    {
        0 => Tweaks.Count == 0 && _optimization.IsBusy ? "Reading your settings" : "Nothing left to change",
        1 => "1 change ready",
        var count => $"{count.ToString(CultureInfo.CurrentCulture)} changes ready",
    };

    public string ApplyText => _optimization.IsBusy ? "Reading your settings" : "Review and apply";

    public string AlreadyText
    {
        get
        {
            var on = Tweaks.Count(t => t.IsApplied);
            return on == 0 ? $"{Tweaks.Count} tweaks in this level" : $"{on} of {Tweaks.Count} already on";
        }
    }

    public bool NeedsAdmin => !DemoMode.IsOn && Tweaks.Any(t => t.NeedsElevation && !t.IsApplied);

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public void OnNavigatedTo() => _ = LoadAsync();

    public void OnNavigatedFrom() => Message = null;

    private async Task LoadAsync()
    {
        await _optimization.LoadAsync();
        Show();
    }

    private void Show()
    {
        _optimization.SelectedPreset = Presets[_level];
        Tweaks.Clear();
        // What can be changed comes first, then what is already on, then what needs administrator rights.
        foreach (var tweak in _optimization.Tweaks.Where(t => t.Tweak.IsIn(Presets[_level])).OrderBy(t => t.CanSelect ? 0 : t.IsApplied ? 1 : 2))
        {
            Tweaks.Add(tweak);
        }

        OnPropertyChanged(nameof(LevelName));
        OnPropertyChanged(nameof(LevelText));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(AlreadyText));
        OnPropertyChanged(nameof(NeedsAdmin));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private async Task ApplyAsync()
    {
        if (DemoMode.IsOn)
        {
            Message = "This is the demo, so nothing was changed.";
            return;
        }

        await _optimization.ApplySelectedAsync();
        Message = _optimization.Message;
        Show();
    }
}

public enum CareState
{
    Waiting,
    Checking,
    Good,
    Attention,
}

/// <summary>One of the four things the Care page checks.</summary>
public sealed class CareCheck(string name, string action, Func<Task<(CareState State, string Note)>> run, Action open) : ObservableObject
{
    private CareState _state;
    private string _note = "Not checked yet";

    public string Name { get; } = name;

    public string Action { get; } = action;

    public IRelayCommand OpenCommand { get; } = new RelayCommand(open);

    public CareState State { get => _state; private set => SetProperty(ref _state, value); }

    public string Note { get => _note; private set => SetProperty(ref _note, value); }

    public async Task RunAsync(TimeSpan atLeast, ILogger logger)
    {
        State = CareState.Checking;
        Note = "Checking";
        var shown = Task.Delay(atLeast);
        (CareState State, string Note) result;
        try
        {
            result = await run();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception or System.Management.ManagementException or System.Runtime.InteropServices.COMException)
        {
            logger.LogWarning(ex, "Care check {Name} failed", Name);
            result = (CareState.Attention, "Could not be checked: " + ex.Message);
        }

        await shown;
        (State, Note) = result;
    }
}

/// <summary>The Care page: one button checks space, updates, drivers and startup. It only looks; fixing happens on the detail pages.</summary>
public sealed class CareViewModel : ObservableObject
{
    private const long WorthCleaning = 500L * 1024 * 1024;
    private const int ManyStartupApps = 6;

    private readonly ILogger<CareViewModel> _logger;
    private bool _isScanning;
    private bool _hasResult;

    public CareViewModel(
        CleanupService cleanup,
        UpdateCenterService updates,
        IDriverInventory drivers,
        IStartupManager startup,
        IModuleCatalog catalog,
        INavigationService navigation,
        ILogger<CareViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        ArgumentNullException.ThrowIfNull(updates);
        ArgumentNullException.ThrowIfNull(drivers);
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(navigation);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        Checks =
        [
            new("Temporary files", "Review", () => Demo("12.4 GB can go", CareState.Attention) ?? CheckFilesAsync(cleanup), () => navigation.NavigateTo(ModuleIds.Maintenance)),
            new("App updates", "Review", () => Demo("4 apps have a newer version", CareState.Attention) ?? CheckUpdatesAsync(updates), () => navigation.NavigateTo(ModuleIds.Updates)),
            new("Drivers", "Review", () => Demo("Every device works", CareState.Good) ?? CheckDriversAsync(drivers), () => navigation.NavigateTo(ModuleIds.Drivers)),
            new("Startup apps", "Review", () => Demo("7 apps start with Windows", CareState.Attention) ?? CheckStartupAsync(startup), () => navigation.NavigateTo(ModuleIds.Maintenance)),
        ];
        Links = ModuleLink.For(ModuleSections.CareModules, catalog, navigation);
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !_isScanning);
    }

    public IReadOnlyList<CareCheck> Checks { get; }

    public IReadOnlyList<ModuleLink> Links { get; }

    public IAsyncRelayCommand ScanCommand { get; }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                ScanCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public int Findings => Checks.Count(c => c.State == CareState.Attention);

    public string BigText => _isScanning ? $"{Checks.Count(c => c.State is CareState.Good or CareState.Attention)}/{Checks.Count}"
        : _hasResult ? Findings.ToString(CultureInfo.CurrentCulture) : "Ready";

    public string SmallText => _isScanning ? "Checking" : !_hasResult ? "Nothing checked yet" : Findings switch
    {
        0 => "All good",
        1 => "thing to review",
        _ => "things to review",
    };

    public string ButtonText => _isScanning ? "Checking your PC" : _hasResult ? "Check again" : "Check my PC";

    internal async Task ScanAsync()
    {
        IsScanning = true;
        Refresh();
        // All four run side by side; the first results are held back a little so each one can be read as it lands.
        await Task.WhenAll(Checks.Select(async (check, i) =>
        {
            await check.RunAsync(TimeSpan.FromMilliseconds(800 + (i * 650)), _logger);
            Refresh();
        }));
        _hasResult = true;
        IsScanning = false;
        Refresh();
    }

    private static Task<(CareState, string)>? Demo(string note, CareState state)
        => DemoMode.IsOn ? Task.FromResult((state, note)) : null;

    private static async Task<(CareState, string)> CheckFilesAsync(CleanupService cleanup)
    {
        var bytes = (await cleanup.ScanAsync()).Where(r => !r.IsBlocked).Sum(r => r.Bytes);
        return bytes >= WorthCleaning ? (CareState.Attention, $"{ByteFormatter.Format(bytes)} can go") : (CareState.Good, "Nothing worth cleaning");
    }

    private static async Task<(CareState, string)> CheckUpdatesAsync(UpdateCenterService updates)
    {
        await updates.CheckSoftwareAsync();
        return updates.SoftwareError is { } error ? (CareState.Attention, error) : updates.UnpinnedUpdates.Count switch
        {
            0 => (CareState.Good, "Every app is current"),
            1 => (CareState.Attention, "1 app has a newer version"),
            var count => (CareState.Attention, $"{count} apps have a newer version"),
        };
    }

    private static async Task<(CareState, string)> CheckDriversAsync(IDriverInventory drivers)
    {
        var problems = (await drivers.GetProblemDevicesAsync()).Count(d => !d.IsDisabled);
        return problems switch
        {
            0 => (CareState.Good, "Every device works"),
            1 => (CareState.Attention, "1 device has a problem"),
            _ => (CareState.Attention, $"{problems} devices have a problem"),
        };
    }

    private static async Task<(CareState, string)> CheckStartupAsync(IStartupManager startup)
    {
        var enabled = (await Task.Run(startup.List)).Count(i => i.IsEnabled);
        var text = enabled == 1 ? "1 app starts with Windows" : $"{enabled} apps start with Windows";
        return (enabled >= ManyStartupApps ? CareState.Attention : CareState.Good, text);
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Findings));
        OnPropertyChanged(nameof(BigText));
        OnPropertyChanged(nameof(SmallText));
        OnPropertyChanged(nameof(ButtonText));
    }
}

/// <summary>Shown in the demo instead of a detail page, because those pages work on the real PC.</summary>
public sealed class DemoPageViewModel(string title)
{
    public string Title { get; } = title;
}
