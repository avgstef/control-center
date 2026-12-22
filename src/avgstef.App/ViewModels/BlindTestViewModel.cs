using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.Core.BlindTest;
using avgstef.Resources.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

public sealed class BlindTestOption(BlindTestDefinition definition, int order) : ObservableObject
{
    private bool _isSelected;

    public BlindTestDefinition Definition { get; } = definition;

    public string NameA => Definition.NameA;

    public string NameB => Definition.NameB;

    public string Question => Definition.Question;

    public int EntranceDelay { get; } = 80 + (order * 70);

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class BlindDot : ObservableObject
{
    private bool _isDone;

    public bool IsDone { get => _isDone; set => SetProperty(ref _isDone, value); }
}

public sealed class BlindTestViewModel : ObservableObject, IPageLifecycle
{
    private readonly BlindTestService _service;
    private BlindTestOption? _selected;
    private bool _isRevealing;
    private int _score;

    public BlindTestViewModel(BlindTestService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        SelectCommand = new RelayCommand<BlindTestOption>(Select);
        StartCommand = new AsyncRelayCommand(() => _selected is null ? Task.CompletedTask : _service.StartAsync(_selected.Definition));
        GuessACommand = new AsyncRelayCommand(() => _service.GuessAsync(BlindChoice.A));
        GuessBCommand = new AsyncRelayCommand(() => _service.GuessAsync(BlindChoice.B));
        StopCommand = new RelayCommand(() => _service.Stop(null));
        AgainCommand = new RelayCommand(() => _service.Stop(null));
        for (var i = 0; i < BlindTestRun.DefaultRounds; i++)
        {
            Dots.Add(new BlindDot());
        }

        _service.Changed += (_, _) => Refresh();
    }

    public ObservableCollection<BlindTestOption> Options { get; } = [];

    public ObservableCollection<BlindDot> Dots { get; } = [];

    /// <summary>Rounds turned over so far on the result screen.</summary>
    public ObservableCollection<BlindRound> Revealed { get; } = [];

    public IRelayCommand<BlindTestOption> SelectCommand { get; }

    public IAsyncRelayCommand StartCommand { get; }

    public IAsyncRelayCommand GuessACommand { get; }

    public IAsyncRelayCommand GuessBCommand { get; }

    public IRelayCommand StopCommand { get; }

    public IRelayCommand AgainCommand { get; }

    public bool IsReady => _service.Phase == BlindPhase.Ready;

    public bool IsRunning => _service.Phase is BlindPhase.Switching or BlindPhase.Playing;

    public bool IsSwitching => _service.Phase == BlindPhase.Switching;

    public bool IsFinished => _service.Phase == BlindPhase.Finished;

    public bool IsPractice => _service.Run?.Definition.RunsInsideApp == true;

    /// <summary>True when the moving sample must drop every other frame.</summary>
    public bool ShowHalfFrames => IsPractice && _service.Run is { IsComplete: false } run && run.CurrentSetup == BlindChoice.A;

    public string NameA => _service.Run?.Definition.NameA ?? string.Empty;

    public string NameB => _service.Run?.Definition.NameB ?? string.Empty;

    public string RoundText => _service.Run is { } run ? $"Round {run.CurrentRound} of {run.TotalRounds}" : string.Empty;

    public string RunHint => IsPractice
        ? "Watch the bars move, then answer. F9 and F10 work too. Answers stay hidden until the end."
        : "Switch to your game now. Play a little, then press F9 or F10. F8 stops the test.";

    public string? Problem => _service.Problem;

    public string Intro => _selected?.Definition.RunsInsideApp != false
        ? $"{BlindTestRun.DefaultRounds} short rounds in this window. Good for learning how it works."
        : $"{BlindTestRun.DefaultRounds} rounds in your own game, in borderless or windowed mode. All screens go black before every round, even when nothing changes, so the switch gives no hint. Turn off your monitor's own Hz display first. Your refresh rate is put back at the end."
            + (Demo.DemoMode.IsOn ? " In this demo the screen itself does not change." : string.Empty);

    public bool HasOnlyPractice => Options.Count == 1;

    public bool IsRevealing { get => _isRevealing; private set { if (SetProperty(ref _isRevealing, value)) { NotifyResult(); } } }

    public int Score { get => _score; private set => SetProperty(ref _score, value); }

    public bool CanTell => !IsRevealing && _service.Run is { IsComplete: true } run && run.Verdict().CanTell;

    public bool CannotTell => !IsRevealing && _service.Run is { IsComplete: true } run && !run.Verdict().CanTell;

    public string ResultTitle => IsRevealing ? "Checking your answers" : CanTell ? "You can tell." : "You can’t tell.";

    public string ResultText
    {
        get
        {
            if (IsRevealing || _service.Run is not { IsComplete: true } run)
            {
                return "Now you see which setting was really on.";
            }

            var verdict = run.Verdict();
            var luck = verdict.LuckPercent < 1 ? "less than 1" : verdict.LuckPercent.ToString("0", CultureInfo.CurrentCulture);
            return $"Pure luck gives this score or better {luck}% of the time. " + (verdict.CanTell
                ? "That is rare enough to count as a real difference."
                : $"You need {BlindTestVerdict.NeededFor(run.TotalRounds)} or more to count as a real difference.");
        }
    }

    public string TestName => $"{NameA} or {NameB}";

    public void OnNavigatedTo()
    {
        var tests = BlindTestPlanner.For(_service.PrimaryDisplay()?.AvailableRefreshRates ?? []);
        if (!tests.SequenceEqual(Options.Select(o => o.Definition)))
        {
            Options.Clear();
            for (var i = 0; i < tests.Count; i++)
            {
                Options.Add(new BlindTestOption(tests[i], i));
            }

            Select(Options[0]);
            OnPropertyChanged(nameof(HasOnlyPractice));
        }
    }

    public void OnNavigatedFrom()
    {
        // The warm-up lives on this page; a real test goes on while you are in your game.
        if (IsRunning && IsPractice)
        {
            _service.Stop(null);
        }
    }

    private void Select(BlindTestOption? option)
    {
        if (option is null)
        {
            return;
        }

        _selected = option;
        foreach (var other in Options)
        {
            other.IsSelected = ReferenceEquals(other, option);
        }

        OnPropertyChanged(nameof(Intro));
    }

    private void Refresh()
    {
        var answered = _service.Run?.Answered ?? 0;
        for (var i = 0; i < Dots.Count; i++)
        {
            Dots[i].IsDone = i < answered;
        }

        if (IsFinished)
        {
            _ = RevealAsync(_service.Run!);
        }

        OnPropertyChanged(string.Empty);
    }

    private async Task RevealAsync(BlindTestRun run)
    {
        Revealed.Clear();
        Score = 0;
        IsRevealing = true;
        var pause = MotionSettings.AnimationsEnabled ? 170 : 0;
        await Task.Delay(pause * 3);
        foreach (var round in run.Rounds)
        {
            Revealed.Add(round);
            Score += round.IsCorrect ? 1 : 0;
            await Task.Delay(pause);
        }

        await Task.Delay(pause * 2);
        IsRevealing = false;
    }

    private void NotifyResult()
    {
        OnPropertyChanged(nameof(CanTell));
        OnPropertyChanged(nameof(CannotTell));
        OnPropertyChanged(nameof(ResultTitle));
        OnPropertyChanged(nameof(ResultText));
    }
}
