using avgstef.Core.Formatting;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using avgstef.App.Services;
using avgstef.Core.Activity;
using avgstef.Core.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

/// <summary>One connected display.</summary>
public sealed class DisplayItemViewModel : ObservableObject
{
    private int _selectedRate;

    public DisplayItemViewModel(DisplayInfo display, Func<DisplayItemViewModel, int, Task> apply)
    {
        Display = display;
        _selectedRate = display.MaxRefreshRate;
        ApplyMaxCommand = new AsyncRelayCommand(() => apply(this, Display.MaxRefreshRate), () => Display.IsBelowMaximum);
        ApplySelectedCommand = new AsyncRelayCommand(() => apply(this, _selectedRate), () => _selectedRate != Display.CurrentRefreshRate);
    }

    public DisplayInfo Display { get; }

    public string Name => Display.FriendlyName + (Display.IsPrimary ? " · main display" : string.Empty);

    public string ResolutionText => string.Create(CultureInfo.CurrentCulture, $"{Display.Width} × {Display.Height}");

    public string CurrentText => string.Create(CultureInfo.CurrentCulture, $"{Display.CurrentRefreshRate} Hz");

    public string MaxText => string.Create(CultureInfo.CurrentCulture, $"{Display.MaxRefreshRate} Hz");

    public bool IsBelowMaximum => Display.IsBelowMaximum;

    public string StatusText => Display.IsBelowMaximum
        ? string.Create(CultureInfo.CurrentCulture, $"Running at {Display.CurrentRefreshRate} Hz, but this display can do {Display.MaxRefreshRate} Hz at this resolution. Games feel smoother at the higher rate.")
        : string.Create(CultureInfo.CurrentCulture, $"Running at its best refresh rate for {Display.Width} × {Display.Height}.");

    public string HdrText => Display.HdrSupported switch
    {
        true when Display.HdrEnabled == true => "HDR on" + (Display.BitsPerColor is { } bits ? string.Create(CultureInfo.CurrentCulture, $" · {bits}-bit colour") : string.Empty),
        true => "HDR available but off (turn it on in Settings › Display › HDR)",
        false => "No HDR",
        _ => "HDR not reported",
    };

    public IReadOnlyList<int> Rates => Display.AvailableRefreshRates;

    public int SelectedRate
    {
        get => _selectedRate;
        set
        {
            if (SetProperty(ref _selectedRate, value))
            {
                ApplySelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand ApplyMaxCommand { get; }

    public IAsyncRelayCommand ApplySelectedCommand { get; }
}

/// <summary>
/// Display check: catches monitors running below their refresh rate, shows HDR state and Windows' game-related
/// graphics options. A refresh rate change reverts by itself after 15 seconds unless you keep it.
/// </summary>
public sealed class DisplayCheckViewModel : ObservableObject
{
    public const int RevertSeconds = 15;

    private readonly IDisplayService _displays;
    private readonly IGameSettingsStore _settings;
    private readonly IConfirmationService _confirm;
    private readonly IActivityLog _activity;
    private readonly ILogger<DisplayCheckViewModel> _logger;
    private DispatcherTimer? _countdown;
    private (string Device, int PreviousRate, string Name)? _pending;
    private int _secondsLeft;
    private string? _message;
    private bool _windowedOptimizations;
    private bool _variableRefreshRate;

    public DisplayCheckViewModel(IDisplayService displays, IGameSettingsStore settings, IConfirmationService confirm, IActivityLog activity, ILogger<DisplayCheckViewModel> logger)
    {
        _displays = displays ?? throw new ArgumentNullException(nameof(displays));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        RefreshCommand = new RelayCommand(Load);
        KeepCommand = new RelayCommand(Keep, () => _pending is not null);
        RevertCommand = new RelayCommand(Revert, () => _pending is not null);
    }

    public ObservableCollection<DisplayItemViewModel> Displays { get; } = [];

    public IRelayCommand RefreshCommand { get; }

    public IRelayCommand KeepCommand { get; }

    public IRelayCommand RevertCommand { get; }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public bool IsEmpty => Displays.Count == 0;

    public bool HasPendingChange => _pending is not null;

    public string PendingText => _pending is { } p
        ? string.Create(CultureInfo.CurrentCulture, $"Does {p.Name} look right? It goes back to {p.PreviousRate} Hz in {_secondsLeft} s unless you keep the change.")
        : string.Empty;

    public string Summary => Displays.Count == 0
        ? "No displays reported."
        : Displays.Any(d => d.IsBelowMaximum)
            ? $"{Amount.Of(Displays.Count(d => d.IsBelowMaximum), "display")} could run faster."
            : "Every display runs at its best refresh rate.";

    public bool WindowedOptimizations
    {
        get => _windowedOptimizations;
        set
        {
            if (SetProperty(ref _windowedOptimizations, value))
            {
                SaveGlobal();
            }
        }
    }

    public bool VariableRefreshRate
    {
        get => _variableRefreshRate;
        set
        {
            if (SetProperty(ref _variableRefreshRate, value))
            {
                SaveGlobal();
            }
        }
    }

    public void OnShown() => Load();

    public void OnHidden()
    {
        // Leaving the tab never strands a trial refresh rate: it is put back straight away.
        if (_pending is not null)
        {
            Revert();
        }
    }

    internal void Load()
    {
        Displays.Clear();
        foreach (var display in _displays.List())
        {
            Displays.Add(new DisplayItemViewModel(display, ApplyAsync));
        }

        var global = _settings.ReadGlobal();
        _windowedOptimizations = global.WindowedOptimizations;
        _variableRefreshRate = global.VariableRefreshRate;
        OnPropertyChanged(nameof(WindowedOptimizations));
        OnPropertyChanged(nameof(VariableRefreshRate));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Summary));
    }

    internal async Task ApplyAsync(DisplayItemViewModel item, int rate)
    {
        if (_pending is not null)
        {
            Message = "Keep or undo the last change first.";
            return;
        }

        if (!await _confirm.ConfirmAsync($"Switch {item.Display.FriendlyName} to {rate} Hz?",
                $"The screen may go dark for a moment. If it does not come back or looks wrong, it returns to {item.Display.CurrentRefreshRate} Hz by itself after {RevertSeconds} seconds.",
                "Switch"))
        {
            return;
        }

        var previous = item.Display.CurrentRefreshRate;
        var result = _displays.SetRefreshRate(item.Display.DeviceName, rate);
        Message = result.Message;
        if (!result.Succeeded || rate == previous)
        {
            Load();
            return;
        }

        _pending = (item.Display.DeviceName, previous, item.Display.FriendlyName);
        _secondsLeft = RevertSeconds;
        _countdown = new DispatcherTimer { Interval = Demo.Film.Time(TimeSpan.FromSeconds(1)) };
        _countdown.Tick += (_, _) =>
        {
            _secondsLeft--;
            OnPropertyChanged(nameof(PendingText));
            if (_secondsLeft <= 0)
            {
                Revert();
            }
        };
        _countdown.Start();
        NotifyPending();
        Load();
    }

    private void Keep()
    {
        if (_pending is not { } pending)
        {
            return;
        }

        StopCountdown();
        _activity.Record(ActivitySeverity.Success, $"Refresh rate changed: {pending.Name}", Message);
        Message = "Kept. The new refresh rate stays after restarting.";
        NotifyPending();
        Load();
    }

    private void Revert()
    {
        if (_pending is not { } pending)
        {
            return;
        }

        StopCountdown();
        var result = _displays.SetRefreshRate(pending.Device, pending.PreviousRate);
        Message = result.Succeeded ? string.Create(CultureInfo.CurrentCulture, $"Back to {pending.PreviousRate} Hz.") : result.Message;
        _logger.LogInformation("Refresh rate change on {Device} reverted: {Result}", pending.Device, result.Message);
        NotifyPending();
        Load();
    }

    private void StopCountdown()
    {
        _countdown?.Stop();
        _countdown = null;
        _pending = null;
    }

    private void NotifyPending()
    {
        OnPropertyChanged(nameof(HasPendingChange));
        OnPropertyChanged(nameof(PendingText));
        KeepCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
    }

    private void SaveGlobal()
    {
        var result = _settings.WriteGlobal(new GlobalGraphicsSettings(_windowedOptimizations, _variableRefreshRate));
        Message = result.Message;
    }
}
