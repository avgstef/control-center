using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Demo;
using avgstef.App.Hud;
using avgstef.App.Services;
using avgstef.Core.Hud;
using avgstef.Core.Modules;
using avgstef.Core.Performance;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>A saved measurement in the list.</summary>
public sealed class FrameRunRow
{
    private readonly Action<FrameRunRow, string> _rename;

    public FrameRunRow(FrameRun run, bool isBefore, bool isAfter, Action<FrameRunRow> asBefore, Action<FrameRunRow> asAfter, Action<FrameRunRow> delete, Action<FrameRunRow, string> rename)
    {
        Run = run;
        IsBefore = isBefore;
        IsAfter = isAfter;
        _rename = rename;
        BeforeCommand = new RelayCommand(() => asBefore(this));
        AfterCommand = new RelayCommand(() => asAfter(this));
        DeleteCommand = new RelayCommand(() => delete(this));
    }

    public FrameRun Run { get; }

    public bool IsBefore { get; }

    public bool IsAfter { get; }

    public string Label
    {
        get => string.IsNullOrWhiteSpace(Run.Label) ? Run.Game : Run.Label;
        set
        {
            if (value != Label)
            {
                _rename(this, value);
            }
        }
    }

    public string When => $"{Run.Game}, {Run.Taken.LocalDateTime.ToString("d MMM HH:mm", CultureInfo.InvariantCulture)}, {Run.Setup}";

    public string Average => Run.Average.ToString("0", CultureInfo.CurrentCulture);

    public string Low => Run.Low1.ToString("0", CultureInfo.CurrentCulture);

    public IRelayCommand BeforeCommand { get; }

    public IRelayCommand AfterCommand { get; }

    public IRelayCommand DeleteCommand { get; }
}

/// <summary>One line of the comparison.</summary>
public sealed record FrameCompareRow(string Name, string Before, string After, string Change, bool IsBetter, bool IsWorse);

/// <summary>The FPS test: measure a game, change something, measure again and see what it did.</summary>
public sealed class FrameTestViewModel : ObservableObject, IPageLifecycle
{
    private static readonly int[] Lengths = [30, 60, 120, 300];

    private readonly FrameTestService _test;
    private readonly FrameService _frames;
    private readonly FrameRunStore _store;
    private readonly HudConfigStore _hud;
    private IDisposable? _live;
    private string? _before;
    private string? _after;
    private string? _newest;

    public FrameTestViewModel(FrameTestService test, FrameService frames, FrameRunStore store, HudConfigStore hud, IElevationService elevation, INavigationService navigation)
    {
        _test = test ?? throw new ArgumentNullException(nameof(test));
        _frames = frames ?? throw new ArgumentNullException(nameof(frames));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _hud = hud ?? throw new ArgumentNullException(nameof(hud));
        ArgumentNullException.ThrowIfNull(elevation);
        ArgumentNullException.ThrowIfNull(navigation);
        NeedsAdmin = !elevation.IsElevated && !DemoMode.IsOn;
        StartCommand = new RelayCommand(_test.Toggle);
        CancelCommand = new RelayCommand(_test.Cancel, () => _test.Phase != FrameTestPhase.Idle);
        RestartAsAdminCommand = new RelayCommand(() => elevation.RestartElevated());
        BlindTestCommand = new RelayCommand(() => navigation.NavigateTo(ModuleIds.BlindTest));
        _test.Changed += (_, _) => ShowTest();
        _store.Changed += (_, _) => ShowRuns();
        _frames.Read += (_, _) => ShowLive();
    }

    public IRelayCommand StartCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public IRelayCommand RestartAsAdminCommand { get; }

    public IRelayCommand BlindTestCommand { get; }

    public bool NeedsAdmin { get; }

    public IReadOnlyList<string> LengthNames { get; } = ["30 s", "1 min", "2 min", "5 min"];

    public int Length
    {
        get => Math.Max(0, Array.IndexOf(Lengths, _test.Seconds));
        set
        {
            if (value >= 0 && value < Lengths.Length && _test.Phase == FrameTestPhase.Idle)
            {
                _test.Seconds = Lengths[value];
                OnPropertyChanged();
            }
        }
    }

    public bool IsIdle => _test.Phase == FrameTestPhase.Idle;

    public bool IsBusy => !IsIdle;

    public string StartText => _test.Phase switch { FrameTestPhase.Idle => "Start test", FrameTestPhase.Waiting => "Waiting for a game", _ => "Finish now" };

    public string Status => _test.Problem ?? _test.Phase switch
    {
        FrameTestPhase.Waiting => "Switch to your game. The test starts as soon as it is in front.",
        FrameTestPhase.Recording => $"Measuring {_test.Game}. Play the same scene in both runs.",
        _ when Shortcut.Length > 0 => $"Start it here or press {Shortcut} in the game.",
        _ => "Start it here, then switch to your game.",
    };

    private string Shortcut => _hud.Current.Shortcuts.GetValueOrDefault(HotkeyAction.FrameTest, string.Empty);

    public double Progress => _test.Progress * 100;

    public string LiveFps => _frames.Current is { } fps ? fps.ToString("0", CultureInfo.CurrentCulture) : "–";

    public double LiveValue => _frames.Current ?? double.NaN;

    public string LiveLow => _frames.Lows is { } low ? $"{low:0} in the slowest 1%" : "Nothing measured yet";

    public string LiveName => _frames.Problem ?? _frames.TargetName ?? "No game in front";

    public ObservableCollection<FrameRunRow> Runs { get; } = [];

    public bool HasRuns => Runs.Count > 0;

    public FrameRun? Before { get; private set; }

    public FrameRun? After { get; private set; }

    public bool CanCompare => Before is not null && After is not null;

    public string Verdict { get; private set; } = string.Empty;

    public IReadOnlyList<FrameCompareRow> Rows { get; private set; } = [];

    public IReadOnlyList<double> BeforeGraph => Before?.Graph ?? [];

    public IReadOnlyList<double> AfterGraph => After?.Graph ?? [];

    public void OnNavigatedTo()
    {
        _live ??= _frames.Use();
        ShowRuns();
        ShowTest();
        ShowLive();
    }

    public void OnNavigatedFrom()
    {
        _live?.Dispose();
        _live = null;
    }

    private void ShowTest()
    {
        foreach (var name in new[] { nameof(IsIdle), nameof(IsBusy), nameof(StartText), nameof(Status), nameof(Progress), nameof(Length) })
        {
            OnPropertyChanged(name);
        }

        CancelCommand.NotifyCanExecuteChanged();
    }

    private void ShowLive()
    {
        if (_live is not null)
        {
            foreach (var name in new[] { nameof(LiveFps), nameof(LiveValue), nameof(LiveLow), nameof(LiveName) })
            {
                OnPropertyChanged(name);
            }
        }
    }

    private void ShowRuns()
    {
        var runs = _store.Current.Runs;

        // A new measurement becomes "after", and the last one of the same game "before".
        if (runs.Count > 0 && (runs[0].Id != _newest || runs.All(r => r.Id != _after)))
        {
            var isNew = _newest is not null && runs[0].Taken > (runs.FirstOrDefault(r => r.Id == _newest)?.Taken ?? DateTimeOffset.MaxValue);
            _after = runs[0].Id;
            _before = isNew ? null : _before;
        }

        _newest = runs.FirstOrDefault()?.Id;

        After = runs.FirstOrDefault(r => r.Id == _after);
        if (runs.All(r => r.Id != _before) || _before == _after)
        {
            _before = runs.FirstOrDefault(r => r.Id != _after && r.Taken < After?.Taken && string.Equals(r.Game, After?.Game, StringComparison.OrdinalIgnoreCase))?.Id;
        }

        Before = runs.FirstOrDefault(r => r.Id == _before);
        Runs.Clear();
        foreach (var run in runs)
        {
            Runs.Add(new FrameRunRow(run, run.Id == _before, run.Id == _after, r => Pick(ref _before, ref _after, r), r => Pick(ref _after, ref _before, r), Delete, Rename));
        }

        Rows = Before is { } b && After is { } a
            ?
            [
                Row("Average FPS", b.Average, a.Average, true),
                Row("Slowest 1%", b.Low1, a.Low1, true),
                Row("Slowest 0.1%", b.Low01, a.Low01, true),
                Row("Stutters per minute", b.Stutters * 60 / Math.Max(1, b.Seconds), a.Stutters * 60 / Math.Max(1, a.Seconds), false),
            ]
            : [];
        Verdict = Before is { } first && After is { } second ? FrameComparison.Verdict(first, second) : HasRuns ? "Measure the same scene again after your change." : string.Empty;
        foreach (var name in new[] { nameof(HasRuns), nameof(Before), nameof(After), nameof(CanCompare), nameof(Verdict), nameof(Rows), nameof(BeforeGraph), nameof(AfterGraph) })
        {
            OnPropertyChanged(name);
        }
    }

    private static FrameCompareRow Row(string name, double before, double after, bool moreIsBetter)
    {
        var change = FrameComparison.Change(before, after);
        var real = moreIsBetter ? Math.Abs(change) >= FrameComparison.Noise : Math.Abs(after - before) >= 1;
        var text = before <= 0 || !moreIsBetter ? (after - before).ToString("+0.#;-0.#;0", CultureInfo.CurrentCulture) : change.ToString("+0.#;-0.#;0", CultureInfo.CurrentCulture) + "%";
        return new FrameCompareRow(name, before.ToString("0.#", CultureInfo.CurrentCulture), after.ToString("0.#", CultureInfo.CurrentCulture), text, real && after > before == moreIsBetter, real && after > before != moreIsBetter);
    }

    private void Pick(ref string? target, ref string? other, FrameRunRow row)
    {
        if (other == row.Run.Id)
        {
            other = target;
        }

        target = row.Run.Id;
        ShowRuns();
    }

    private void Delete(FrameRunRow row) => _store.Update(s => s.Runs.RemoveAll(r => r.Id == row.Run.Id));

    private void Rename(FrameRunRow row, string label)
    {
        var text = (label ?? string.Empty).Trim();
        _store.Update(s =>
        {
            if (s.Runs.Find(r => r.Id == row.Run.Id) is { } run)
            {
                run.Label = text[..Math.Min(text.Length, 40)];
            }
        });
    }
}
