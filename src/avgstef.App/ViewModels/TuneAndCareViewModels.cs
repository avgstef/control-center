using avgstef.Core.Performance;
using avgstef.Core.Changes;
using avgstef.Modules.Changes;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.Core.Results;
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

/// <summary>
/// The Tune page: four levels, the exact changes each one makes on this PC, and one button that asks before applying.
/// It works on the same tweaks as the Optimization page, with the same backup, check and undo.
/// </summary>
public sealed class TuneViewModel : ObservableObject, IPageLifecycle
{
    private static readonly TweakPreset[] Presets = [TweakPreset.PowerSaver, TweakPreset.Balanced, TweakPreset.Gaming, TweakPreset.ExtremePerformance];

    private readonly OptimizationViewModel _optimization;
    private readonly ChangeLedger _ledger;
    private readonly TimeProvider _time;
    private int _level = 2;
    private bool _isShown;
    private string? _message;

    public TuneViewModel(OptimizationViewModel optimization, ChangeLedger ledger, TimeProvider time)
    {
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        TryCommand = new AsyncRelayCommand(TryAsync, () => _optimization!.SelectedCount > 0 && !_optimization.IsBusy);
        _optimization = optimization ?? throw new ArgumentNullException(nameof(optimization));
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => _optimization.SelectedCount > 0 && !_optimization.IsBusy);
        RestartAsAdminCommand = _optimization.RestartAsAdminCommand;
        _optimization.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(OptimizationViewModel.SelectedCount) or nameof(OptimizationViewModel.IsBusy))
            {
                OnPropertyChanged(nameof(CountText));
                OnPropertyChanged(nameof(ApplyText));
                ApplyCommand.NotifyCanExecuteChanged();
                TryCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public IReadOnlyList<string> LevelNames { get; } = ["Eco", "Balanced", "Gaming", "Extreme"];

    public ObservableCollection<TweakItemViewModel> Tweaks { get; } = [];

    public IAsyncRelayCommand ApplyCommand { get; }

    /// <summary>Applies the changes until tomorrow morning; then they go back by themselves.</summary>
    public IAsyncRelayCommand TryCommand { get; }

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
        1 => "1 change chosen, nothing applied yet",
        var count => $"{count.ToString(CultureInfo.CurrentCulture)} changes chosen, nothing applied yet",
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

    public void OnNavigatedTo()
    {
        _isShown = true;
        _ = LoadAsync();
    }

    public void OnNavigatedFrom()
    {
        _isShown = false;
        Message = null;
    }

    private async Task LoadAsync()
    {
        await _optimization.LoadAsync();
        if (_isShown)
        {
            // Not when another page was opened meanwhile: the Optimization page shares these tweaks and their ticks.
            Show();
        }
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
        TryCommand.NotifyCanExecuteChanged();
    }

    private async Task TryAsync()
    {
        if (DemoMode.IsOn && !Film.IsOn)
        {
            Message = "This is the demo, so nothing was changed.";
            return;
        }

        var until = Trial.EndFor(_time.GetLocalNow());
        if (await _optimization.ApplySelectedAsync(until) is not { } applied)
        {
            return;
        }

        Message = _optimization.Message;
        if (applied.Count > 0)
        {
            await _ledger.TryUntilAsync(applied, until);
            Message = Trial.Summary(applied.Count, until, _time.GetLocalNow()) + "\n" + Message;
        }

        Show();
    }

    private async Task ApplyAsync()
    {
        if (DemoMode.IsOn && !Film.IsOn)
        {
            Message = "This is the demo, so nothing was changed.";
            return;
        }

        // After a no the ticks stay as they are, so nothing that was unticked comes back.
        if (await _optimization.ApplySelectedAsync() is null)
        {
            return;
        }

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
        var shown = Task.Delay(Film.Time(atLeast));
        (CareState State, string Note) result;
        try
        {
            result = await run();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning(ex, "Care check {Name} failed", Name);
            result = (CareState.Attention, "Could not be checked: " + PlainError.Explain(ex));
        }

        await shown;
        (State, Note) = result;
    }
}

/// <summary>One place where the PC may be slower than it could be.</summary>
public sealed class SpeedRow(SpeedFinding finding, INavigationService navigation)
{
    public string Name => finding.Name;

    public string Text => finding.Text;

    public CareState State => finding.State switch { SpeedState.Fine => CareState.Good, SpeedState.Lost => CareState.Attention, _ => CareState.Waiting };

    public IReadOnlyList<string> Steps => finding.Steps;

    public bool HasSteps => finding.Steps.Count > 0;

    public bool HasPage => finding is { Target: not null, State: SpeedState.Lost };

    public IRelayCommand OpenCommand { get; } = new RelayCommand(() =>
    {
        if (finding.Target is { } target)
        {
            navigation.NavigateTo(target);
        }
    });
}

/// <summary>The Care page: one button checks space, updates, drivers and startup. It only looks; fixing happens on the detail pages.</summary>
public sealed class CareViewModel : ObservableObject
{
    private const long WorthCleaning = 500L * 1024 * 1024;
    private const int ManyStartupApps = 6;

    private readonly ILogger<CareViewModel> _logger;
    private readonly SpeedFactsReader _speed;
    private readonly INavigationService _navigation;
    private bool _isScanning;
    private bool _hasResult;

    public CareViewModel(
        CleanupService cleanup,
        UpdateCenterService updates,
        IDriverInventory drivers,
        IStartupManager startup,
        SpeedFactsReader speed,
        INavigationService navigation,
        ILogger<CareViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        ArgumentNullException.ThrowIfNull(updates);
        ArgumentNullException.ThrowIfNull(drivers);
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(navigation);
        _speed = speed ?? throw new ArgumentNullException(nameof(speed));
        _navigation = navigation;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        Checks =
        [
            new("Temporary files", "Review", () => Demo("12.4 GB can go", CareState.Attention) ?? CheckFilesAsync(cleanup), () => navigation.NavigateTo(ModuleIds.Cleanup)),
            new("App updates", "Review", () => Demo("4 apps have a newer version", CareState.Attention) ?? CheckUpdatesAsync(updates), () => navigation.NavigateTo(ModuleIds.Updates)),
            new("Drivers", "Review", () => Demo("Every device works", CareState.Good) ?? CheckDriversAsync(drivers), () => navigation.NavigateTo(ModuleIds.Drivers)),
            new("Startup apps", "Review", () => Demo("7 apps start with Windows", CareState.Attention) ?? CheckStartupAsync(startup), () => navigation.NavigateTo(ModuleIds.Startup)),
        ];
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !_isScanning);
    }

    public IReadOnlyList<CareCheck> Checks { get; }

    public IAsyncRelayCommand ScanCommand { get; }

    /// <summary>Speed this PC has but does not give, what is missing first.</summary>
    public IReadOnlyList<SpeedRow> Speed { get; private set; } = [];

    public bool HasSpeed => Speed.Count > 0;

    public string SpeedTitle => Speed.Count(s => s.State == CareState.Attention) switch
    {
        0 => "Your PC gives the speed you paid for",
        1 => "Your PC could be faster in 1 place",
        var count => $"Your PC could be faster in {count} places",
    };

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

    public int Findings => Checks.Count(c => c.State == CareState.Attention) + Speed.Count(s => s.State == CareState.Attention);

    public string Headline => _isScanning ? "Checking your PC" : !_hasResult ? "Check your PC" : Findings switch
    {
        0 => "Everything looks good",
        1 => "1 thing to review",
        var count => $"{count} things to review",
    };

    public string ButtonText => _isScanning ? "Checking" : _hasResult ? "Check again" : "Check now";

    internal async Task ScanAsync()
    {
        IsScanning = true;
        Refresh();
        // All four run side by side; the first results are held back a little so each one can be read as it lands.
        var speed = LookForSpeedAsync();
        await Task.WhenAll(Checks.Select(async (check, i) =>
        {
            await check.RunAsync(TimeSpan.FromMilliseconds(800 + (i * 650)), _logger);
            Refresh();
        }));
        await speed;
        _hasResult = true;
        IsScanning = false;
        Refresh();
    }

    private async Task LookForSpeedAsync()
    {
        IReadOnlyList<SpeedFinding> found;
        try
        {
            found = LostPerformance.Look(await _speed.ReadAsync());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "The search for lost speed failed");
            found = [new SpeedFinding("Speed", SpeedState.Unknown, "Could not be checked: " + PlainError.Explain(ex), [])];
        }

        Speed = found.OrderBy(f => f.State switch { SpeedState.Lost => 0, SpeedState.Unknown => 1, _ => 2 }).Select(f => new SpeedRow(f, _navigation)).ToList();
        OnPropertyChanged(nameof(Speed));
        OnPropertyChanged(nameof(HasSpeed));
        OnPropertyChanged(nameof(SpeedTitle));
    }

    private static Task<(CareState, string)>? Demo(string note, CareState state)
        => DemoMode.IsOn && !Film.IsOn ? Task.FromResult((state, note)) : null;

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
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(ButtonText));
    }
}

/// <summary>Shown in the demo instead of a detail page, because those pages work on the real PC.</summary>
/// <param name="parts">Parts that only read avgstef's own sample data, by the name of the section.</param>
public sealed class DemoPageViewModel(string title, IReadOnlyDictionary<string, Func<object>>? parts = null) : ObservableObject, IPageWithSections
{
    private object? _content;

    public string Title { get; } = title;

    public string? CurrentSection { get; private set; }

    /// <summary>A part that can be shown with sample data, or null.</summary>
    public object? Content
    {
        get => _content;
        private set
        {
            if (SetProperty(ref _content, value))
            {
                OnPropertyChanged(nameof(HasContent));
            }
        }
    }

    public bool HasContent => _content is not null;

    public void ShowSection(string sectionId)
    {
        CurrentSection = sectionId;
        Content = parts?.TryGetValue(sectionId, out var create) == true ? create() : null;
        OnPropertyChanged("SelectedTab");
    }
}
