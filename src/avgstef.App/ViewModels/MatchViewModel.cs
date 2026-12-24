using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.Core.Gaming;
using avgstef.Core.Results;
using avgstef.Modules.Gaming;
using avgstef.WindowsIntegration.Sound;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

/// <summary>One line of the check before a match.</summary>
public sealed class MatchRow(MatchPoint point, IRelayCommand fix)
{
    public string Name => point.Name;

    public string Text => point.Text ?? "Fine";

    public bool IsFine => point.IsFine;

    public string Action => point.Action;

    public bool HasAction => point is { IsFine: false, Target: not null };

    public IRelayCommand FixCommand { get; } = fix;
}

/// <summary>A game with a strict anti-cheat that always gets a clean match.</summary>
public sealed class CleanGameRow(string id, string name, bool isOn, Action<string, bool> change) : ObservableObject
{
    private bool _isOn = isOn;

    public string Name { get; } = name;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (SetProperty(ref _isOn, value))
            {
                change(id, value);
            }
        }
    }
}

/// <summary>Games, Match check: what can spoil the next match, and what an anti-cheat may not like.</summary>
public sealed class MatchViewModel : ObservableObject, IPageLifecycle
{
    private readonly MatchFactsReader _reader;
    private readonly CleanMatchService _clean;
    private readonly GameBoostService _boost;
    private readonly GamingConfigStore _config;
    private readonly IRunningProcesses _processes;
    private readonly IMicrophone _microphone;
    private readonly INavigationService _navigation;
    private readonly ILogger<MatchViewModel> _logger;
    private bool _isChecking;
    private string _headline = "Ready to play?";
    private string? _message;

    public MatchViewModel(
        MatchFactsReader reader,
        CleanMatchService clean,
        GameBoostService boost,
        GamingConfigStore config,
        IRunningProcesses processes,
        IMicrophone microphone,
        INavigationService navigation,
        ILogger<MatchViewModel> logger)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _clean = clean ?? throw new ArgumentNullException(nameof(clean));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _microphone = microphone ?? throw new ArgumentNullException(nameof(microphone));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => !_isChecking);
        _clean.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(IsClean));
            OnPropertyChanged(nameof(CleanText));
        };
    }

    public IAsyncRelayCommand CheckCommand { get; }

    public IReadOnlyList<MatchRow> Points { get; private set; } = [];

    public IReadOnlyList<WatchedProgram> Programs { get; private set; } = [];

    public bool HasPrograms => Programs.Count > 0;

    public string ProgramsText => HasPrograms ? "Running now, and not liked by some anti-cheats" : "Nothing is running that anti-cheats are known to dislike.";

    public IReadOnlyList<CleanGameRow> Games { get; private set; } = [];

    public bool HasGames => Games.Count > 0;

    public string Headline { get => _headline; private set => SetProperty(ref _headline, value); }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public bool IsChecking => _isChecking;

    public string ButtonText => _isChecking ? "Checking" : Points.Count > 0 ? "Check again" : "Check now";

    public bool IsClean
    {
        get => _clean.IsOn;
        set
        {
            if (value != _clean.IsOn)
            {
                _clean.Toggle();
            }
        }
    }

    public string CleanText => _clean.IsOn ? "Overlay, crosshair and case fan control are paused. They come back after the match." : "Pauses avgstef’s overlay, crosshair and case fan control until the match is over.";

    public void OnNavigatedTo()
    {
        var chosen = _config.Current.CleanGames;
        Games = _boost.Games.Where(g => AntiCheat.IsStrict(g.Name) || chosen.Contains(g.Id, StringComparer.OrdinalIgnoreCase))
            .Select(g => new CleanGameRow(g.Id, g.Name, chosen.Contains(g.Id, StringComparer.OrdinalIgnoreCase), Always)).ToList();
        OnPropertyChanged(nameof(Games));
        OnPropertyChanged(nameof(HasGames));
    }

    public void OnNavigatedFrom()
    {
    }

    internal async Task CheckAsync()
    {
        if (_isChecking)
        {
            return;
        }

        _isChecking = true;
        Message = null;
        Refresh();
        try
        {
            Programs = DemoMode.IsOn ? AntiCheat.Running([new RunningProcess(1, "RTSS", null)]) : AntiCheat.Running(await Task.Run(_processes.Snapshot));
            OnPropertyChanged(nameof(Programs));
            OnPropertyChanged(nameof(HasPrograms));
            OnPropertyChanged(nameof(ProgramsText));
            var points = MatchCheck.Look(await _reader.ReadAsync());
            Points = points.OrderBy(p => p.IsFine).Select(p => new MatchRow(p, new RelayCommand(() => Fix(p)))).ToList();
            Headline = MatchCheck.Summary(points);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "The check before a match failed");
            Message = "The check did not finish: " + PlainError.Explain(ex);
        }
        finally
        {
            _isChecking = false;
            OnPropertyChanged(nameof(Points));
            Refresh();
        }
    }

    private void Fix(MatchPoint point)
    {
        if (point.Target == MatchCheck.UnmuteMicrophone)
        {
            Message = DemoMode.IsOn ? "This is the demo, so nothing was changed." : _microphone.Unmute() ? "Your microphone is on again." : "Windows did not switch the microphone on. Look in the sound settings.";
            if (!DemoMode.IsOn)
            {
                var message = Message;
                _ = CheckAsync().ContinueWith(_ => Message = message, TaskScheduler.FromCurrentSynchronizationContext());
            }
        }
        else if (point.Target is { } target)
        {
            _navigation.NavigateTo(target);
        }
    }

    private void Always(string id, bool on)
    {
        var config = _config.Current;
        config.CleanGames.RemoveAll(g => string.Equals(g, id, StringComparison.OrdinalIgnoreCase));
        if (on)
        {
            config.CleanGames.Add(id);
        }

        _config.Save(config);
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(ButtonText));
        CheckCommand.NotifyCanExecuteChanged();
    }
}
