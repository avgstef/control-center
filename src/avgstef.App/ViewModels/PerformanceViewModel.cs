using System.Collections.ObjectModel;
using System.Globalization;
using avgstef.App.Services;
using avgstef.Core.Performance;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>One profile as a tile.</summary>
public sealed class ProfileTile(PerformanceProfile profile, bool isActive, IRelayCommand use) : ObservableObject
{
    private bool _isActive = isActive;

    public string Id => profile.Id;

    public string Name => profile.Name;

    public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }

    public IRelayCommand UseCommand { get; } = use;

    public string IconKey => profile.Id switch
    {
        PerformanceProfiles.Quiet => "Icon.Restore",
        PerformanceProfiles.Fast => "Icon.Rocket",
        PerformanceProfiles.Standard => "Icon.Check",
        _ => "Icon.Sliders",
    };

    public string Note
    {
        get
        {
            var parts = new List<string>
            {
                profile.Fan.Mode switch { FanMode.Curve => "Fan curve", FanMode.Fixed => $"Fan {profile.Fan.FixedSpeed:0}%", _ => "Automatic fan" },
                profile.Graphics.IsOverclocked ? $"{profile.Graphics.Core:+0;-0;0}/{profile.Graphics.Memory:+0;-0;0} MHz" : $"{profile.Graphics.Power}% power",
            };
            return string.Join(", ", parts);
        }
    }
}

/// <summary>A motherboard fan with its rule.</summary>
public sealed class BoardFanRow : ObservableObject
{
    private static readonly IReadOnlyList<FanPoint>[] Curves = [FanSetting.Quiet, FanSetting.Balanced, FanSetting.Cool];
    private readonly PerformanceConfigStore _store;
    private FanReading _reading;

    public BoardFanRow(FanReading reading, PerformanceConfigStore store)
    {
        _reading = reading;
        _store = store;
    }

    public string Id => _reading.Id;

    public string Name => _reading.Name;

    public string Now => string.Join("   ", new[]
    {
        _reading.Rpm is { } rpm ? rpm.ToString("0", CultureInfo.CurrentCulture) + " rpm" : null,
        _reading.Speed is { } speed ? speed.ToString("0", CultureInfo.CurrentCulture) + "%" : null,
    }.OfType<string>());

    public IReadOnlyList<string> Modes { get; } = ["BIOS", "Quiet", "Balanced", "Cool"];

    public IReadOnlyList<string> Sources { get; } = ["Processor", "Graphics card"];

    public int Mode
    {
        get => _store.Current.Fans.TryGetValue(Id, out var rule) && rule.Setting.Mode == FanMode.Curve
            ? 1 + Math.Max(0, Array.FindIndex(Curves, c => c.SequenceEqual(rule.Setting.Curve)))
            : 0;
        set
        {
            if (value == Mode)
            {
                return;
            }

            _store.Update(c =>
            {
                if (value <= 0)
                {
                    c.Fans.Remove(Id);
                    return;
                }

                var source = c.Fans.TryGetValue(Id, out var old) ? old.Source : "cpu";
                c.Fans[Id] = new ExtraFan { Name = Name, Source = source, Setting = new FanSetting { Mode = FanMode.Curve, Curve = [.. Curves[value - 1]] } };
            });
            OnPropertyChanged(string.Empty);
        }
    }

    public bool HasRule => Mode > 0;

    public int Source
    {
        get => _store.Current.Fans.TryGetValue(Id, out var rule) && rule.Source == "gpu" ? 1 : 0;
        set
        {
            if (value != Source && HasRule)
            {
                _store.Update(c => c.Fans[Id].Source = value == 1 ? "gpu" : "cpu");
                OnPropertyChanged(string.Empty);
            }
        }
    }

    public void Show(FanReading reading)
    {
        _reading = reading;
        OnPropertyChanged(nameof(Now));
    }
}

/// <summary>The Performance page: profiles, graphics card, fans and processor.</summary>
public sealed class PerformanceViewModel : ObservableObject, IPageLifecycle, IPageWithSections
{
    private static readonly string[] Sections = ["graphics", "fans", "processor"];

    private static readonly TimeSpan ShortTest = TimeSpan.FromSeconds(60);

    private readonly PerformanceService _service;
    private readonly PerformanceConfigStore _store;
    private readonly IProcessorPower _processor;
    private readonly IConfirmationService _confirm;
    private readonly IElevationService _elevation;
    private IDisposable? _watch;
    private CancellationTokenSource? _test;
    private GraphicsLimits? _limits;
    private FanSetting _fan = new();
    private GraphicsTuning _tuning = new();
    private ProcessorTuning _cpu = new(null, null, null, null, null);
    private ProcessorTuning _cpuSaved = new(null, null, null, null, null);
    private string? _message;
    private string? _processorMessage;
    private string? _driverMessage;
    private string _profileName = string.Empty;
    private double _testProgress;
    private double? _score;
    private int _tab;
    private bool _isLoading = true;
    private bool _isDriverBusy;

    public PerformanceViewModel(PerformanceService service, PerformanceConfigStore store, IProcessorPower processor, IConfirmationService confirm, IElevationService elevation, ElevatedStartViewModel afterRestart)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _processor = processor ?? throw new ArgumentNullException(nameof(processor));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
        AfterRestart = afterRestart ?? throw new ArgumentNullException(nameof(afterRestart));

        AddProfileCommand = new RelayCommand(AddProfile, () => _store.Current.Profiles.Count < PerformanceProfiles.Most);
        DeleteProfileCommand = new AsyncRelayCommand(DeleteProfileAsync, () => !Edited.IsBuiltIn);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => !IsTesting && IsChanged);
        ResetCommand = new AsyncRelayCommand(ResetAsync, () => !IsTesting);
        TestCommand = new AsyncRelayCommand(() => RunTestAsync(_tuning.Clone(), keep: false), () => !IsTesting && HasCard);
        StopTestCommand = new RelayCommand(() => _test?.Cancel(), () => IsTesting);
        TestDoubtCommand = new AsyncRelayCommand(() => RunTestAsync((_store.Current.Doubted ?? new GraphicsTuning()).Clone(), keep: false), () => !IsTesting && HasCard);
        KeepDoubtCommand = new RelayCommand(() => Decide(useAgain: true), () => !IsTesting);
        DropDoubtCommand = new RelayCommand(() => Decide(useAgain: false), () => !IsTesting);
        CurveCommand = new RelayCommand<string>(UseCurve);
        CurveChangedCommand = new RelayCommand(SaveFan);
        ApplyProcessorCommand = new RelayCommand(ApplyProcessor, () => _cpu != _cpuSaved);
        ResetProcessorCommand = new RelayCommand(ResetProcessor, () => _store.Current.ProcessorBefore is not null);
        InstallDriverCommand = new AsyncRelayCommand(InstallDriverAsync, () => !_isDriverBusy);
        RemoveDriverCommand = new AsyncRelayCommand(RemoveDriverAsync, () => !_isDriverBusy);
        RestartAsAdminCommand = new RelayCommand(() => Message = _elevation.RestartElevated().Message);

        _service.Updated += (_, _) => ShowReading();
        _service.ProfileChanged += (_, _) => ShowProfile();
    }

    // ------------------------------------------------------------------ profiles

    public ObservableCollection<ProfileTile> Profiles { get; } = [];

    public IRelayCommand AddProfileCommand { get; }

    public IAsyncRelayCommand DeleteProfileCommand { get; }

    /// <summary>The profile that is edited: always the one the user chose, even while a game uses another.</summary>
    private PerformanceProfile Edited => _store.Current.Current;

    public bool CanRename => !Edited.IsBuiltIn;

    public string ProfileName
    {
        get => _profileName;
        set
        {
            if (SetProperty(ref _profileName, value) && CanRename && !string.IsNullOrWhiteSpace(value) && value.Trim() != Edited.Name)
            {
                _store.Update(c => c.Current.Name = value);
                RefreshTiles();
            }
        }
    }

    public string GameNote => _service.IsGameProfile ? $"{_service.Profile.Name} is in use for the running game." : string.Empty;

    /// <summary>Whether the profile really comes back after a restart of Windows.</summary>
    public ElevatedStartViewModel AfterRestart { get; }

    public bool ApplyAtStart { get => _store.Current.ApplyAtStart; set { _store.Update(c => c.ApplyAtStart = value); OnPropertyChanged(); } }

    // ------------------------------------------------------------------ live

    public string? CurrentSection => Sections[_tab];

    public void ShowSection(string sectionId)
    {
        var index = Array.IndexOf(Sections, sectionId);
        Tab = index < 0 ? _tab : index;
    }

    public int Tab
    {
        get => _tab;
        set
        {
            if (SetProperty(ref _tab, value))
            {
                OnPropertyChanged(nameof(IsGraphics));
                OnPropertyChanged(nameof(IsFans));
                OnPropertyChanged(nameof(IsProcessor));
            }
        }
    }

    public bool IsGraphics => _tab == 0;

    public bool IsFans => _tab == 1;

    public bool IsProcessor => _tab == 2;

    public string CardName => _limits?.Name ?? (_isLoading ? "Reading your graphics card" : "No graphics card found that can be controlled");

    public bool HasCard => _limits is not null;

    public bool CanTune => _limits is { } l && (l.CanSetPower || l.CanSetClocks);

    public bool CanSetFan => _limits is { CanSetFan: true };

    public bool NeedsAdmin => !_elevation.IsElevated && !Demo.DemoMode.IsOn;

    public LiveReading Temperature { get; } = new("Temperature", 100, LiveReading.JudgeGraphicsHeat);

    public LiveReading Load { get; } = new("Load", 100);

    public LiveReading FanSpeed { get; } = new("Fan", 100);

    public LiveReading Power { get; } = new("Power", 300);

    public LiveReading Core { get; } = new("Core clock", 3000);

    public IReadOnlyList<LiveReading> Readings => field ??= [Temperature, Load, FanSpeed, Power, Core];

    public double LiveTemperature => _service.Latest.Graphics.Temperature ?? double.NaN;

    public string HeldBack => _service.Latest.Graphics.HeldBackBy switch
    {
        "Temperature" => "Held back by its temperature. More fan speed gives more performance.",
        "Power limit" => "Runs at its power limit, which is normal in games.",
        _ => string.Empty,
    };

    // ------------------------------------------------------------------ graphics card

    public int MinPower => _limits?.MinPower ?? 100;

    public int MaxPower => _limits is { CanSetPower: true } l ? l.MaxPower : 101;

    public int MinCore => _limits?.MinCore ?? 0;

    public int MaxCore => _limits is { CanSetClocks: true } l ? l.MaxCore : 1;

    public int MinMemory => _limits?.MinMemory ?? 0;

    public int MaxMemory => _limits is { CanSetClocks: true } l ? l.MaxMemory : 1;

    public bool CanSetPower => _limits is { CanSetPower: true };

    public bool CanSetClocks => _limits is { CanSetClocks: true };

    public int PowerLimit { get => _tuning.Power; set => Tune(t => t.Power = value); }

    public int CoreOffset { get => _tuning.Core; set => Tune(t => t.Core = value); }

    public int MemoryOffset { get => _tuning.Memory; set => Tune(t => t.Memory = value); }

    public string PowerText => _limits is { DefaultWatts: > 0 } l ? $"{_tuning.Power}%, {l.DefaultWatts * _tuning.Power / 100:0} W" : $"{_tuning.Power}%";

    public string CoreText => $"{_tuning.Core:+0;-0;0} MHz";

    public string MemoryText => $"{_tuning.Memory:+0;-0;0} MHz";

    private bool IsChanged => !_tuning.SameAs(Edited.Graphics);

    private bool NeedsTest => !_store.Current.IsProven(_tuning);

    public string ApplyText => NeedsTest ? "Test and keep" : "Apply";

    public string TuningNote => NeedsTest
        ? "New clocks run a one minute test first. If the card makes a mistake, the old clocks come back."
        : "Changes last until you reset them. avgstef takes them back when it closes.";

    /// <summary>The PC stopped while these clocks were in use; they wait for an answer.</summary>
    public bool HasDoubt => _store.Current.Doubted is not null;

    public string DoubtText => _store.Current.Doubted is { } d
        ? $"Your PC stopped while the card ran at {d.Core:+0;-0;0} MHz core and {d.Memory:+0;-0;0} MHz memory. That can be the overclock or a power cut. Until you decide, the card keeps its normal clocks."
        : string.Empty;

    public IAsyncRelayCommand TestDoubtCommand { get; }

    public IRelayCommand KeepDoubtCommand { get; }

    public IRelayCommand DropDoubtCommand { get; }

    public IAsyncRelayCommand ApplyCommand { get; }

    public IAsyncRelayCommand ResetCommand { get; }

    public IAsyncRelayCommand TestCommand { get; }

    public IRelayCommand StopTestCommand { get; }

    public bool IsTesting => _test is not null;

    public double TestProgress { get => _testProgress; private set => SetProperty(ref _testProgress, value); }

    /// <summary>Result of the last test, comparable on this card only.</summary>
    public string ScoreText => _score is { } score ? $"{score:N0} points" : string.Empty;

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public IRelayCommand RestartAsAdminCommand { get; }

    // ------------------------------------------------------------------ fans

    public IReadOnlyList<string> FanModes { get; } = ["Automatic", "Curve", "Fixed"];

    public int FanModeIndex
    {
        get => (int)_fan.Mode;
        set
        {
            if ((int)_fan.Mode != value && Enum.IsDefined((FanMode)value))
            {
                _fan.Mode = (FanMode)value;
                SaveFan();
            }
        }
    }

    public bool IsCurve => _fan.Mode == FanMode.Curve;

    public bool IsFixed => _fan.Mode == FanMode.Fixed;

    public bool IsAutomaticFan => _fan.Mode == FanMode.Automatic;

    public FanSetting Fan => _fan;

    public double FixedSpeed
    {
        get => _fan.FixedSpeed;
        set
        {
            if (Math.Abs(_fan.FixedSpeed - value) >= 0.5)
            {
                _fan.FixedSpeed = Math.Round(value);
                SaveFan();
            }
        }
    }

    public string FixedText => $"{_fan.FixedSpeed:0}%";

    public IRelayCommand<string> CurveCommand { get; }

    public IRelayCommand CurveChangedCommand { get; }

    public bool HasDriver => _service.IsDriverInstalled;

    public ObservableCollection<BoardFanRow> BoardFans { get; } = [];

    public bool HasBoardFans => BoardFans.Count > 0;

    public string BoardNote => !HasDriver
        ? "The CPU and case fans need a small system driver (PawnIO) that is not part of Windows."
        : _service.FanProblem ?? (_service.Latest.ProcessorTemperature is { } t ? $"Processor {t:0} °C" : "Reading your fans");

    public string? DriverMessage { get => _driverMessage; private set => SetProperty(ref _driverMessage, value); }

    public IAsyncRelayCommand InstallDriverCommand { get; }

    public IAsyncRelayCommand RemoveDriverCommand { get; }

    // ------------------------------------------------------------------ processor

    public IReadOnlyList<string> BoostModes { get; } = ["Off", "On", "Aggressive"];

    public int BoostIndex { get => _cpu.Boost is { } b ? Math.Min(b, 2) : -1; set => Processor(value < 0 || value == BoostIndex ? _cpu : _cpu with { Boost = value }); }

    public double MaxState { get => _cpu.MaxState ?? 100; set => Processor(_cpu with { MaxState = _cpu.MaxState is null ? null : (int)Math.Round(value) }); }

    public double ActiveCores { get => _cpu.ActiveCores ?? 100; set => Processor(_cpu with { ActiveCores = _cpu.ActiveCores is null ? null : (int)Math.Round(value) }); }

    public double Speed { get => 100 - (_cpu.Preference ?? 50); set => Processor(_cpu with { Preference = _cpu.Preference is null ? null : 100 - (int)Math.Round(value) }); }

    public bool HasBoost => _cpu.Boost is not null;

    public bool HasCores => _cpu.ActiveCores is not null;

    public bool HasPreference => _cpu.Preference is not null;

    public string MaxStateText => $"{MaxState:0}%";

    public string ActiveCoresText => ActiveCores >= 100 ? "All" : $"{ActiveCores:0}%";

    public string SpeedText => Speed switch { >= 90 => "Speed first", >= 60 => "Mostly speed", >= 40 => "Balanced", _ => "Saves power" };

    public string? ProcessorMessage { get => _processorMessage; private set => SetProperty(ref _processorMessage, value); }

    public IRelayCommand ApplyProcessorCommand { get; }

    public IRelayCommand ResetProcessorCommand { get; }

    public void OnNavigatedTo()
    {
        _watch ??= _service.Watch();
        ShowProfile();
        LoadProcessor();
        _ = AfterRestart.RefreshAsync();
        _ = LoadLimitsAsync();
    }

    public void OnNavigatedFrom()
    {
        _watch?.Dispose();
        _watch = null;
        Message = DriverMessage = ProcessorMessage = null;
    }

    private async Task LoadLimitsAsync()
    {
        if (_limits is null)
        {
            _limits = await _service.LimitsAsync();
            _isLoading = false;
            Power.Maximum = _limits is { DefaultWatts: > 0 } l ? l.DefaultWatts * l.MaxPower / 100 : 300;
        }

        // The sliders need their limits before their values, or they cut the values to the old limits.
        var tuning = _tuning.Clone();
        OnPropertyChanged(string.Empty);
        _tuning = tuning;
        OnPropertyChanged(string.Empty);
        Commands();
    }

    private void ShowProfile()
    {
        var profile = Edited;
        _fan = profile.Fan.Clone();
        if (!IsTesting)
        {
            _tuning = profile.Graphics.Clone();
        }

        _profileName = profile.Name;
        RefreshTiles();
        if (_service.Problem is { } problem && !IsTesting)
        {
            Message = problem;
        }

        OnPropertyChanged(string.Empty);
        Commands();
    }

    private void RefreshTiles()
    {
        var config = _store.Current;
        var tiles = config.Profiles.Select(profile => new ProfileTile(profile, profile.Id == config.Active, new RelayCommand(() =>
        {
            Message = null;
            _service.Choose(profile.Id);
        }))).ToList();
        ListUpdate.Apply(Profiles, tiles, t => t.Id, (a, b) => a.Name == b.Name && a.Note == b.Note);
        foreach (var tile in Profiles)
        {
            tile.IsActive = tile.Id == config.Active;
        }
    }

    private void ShowReading()
    {
        if (_watch is null)
        {
            return;
        }

        var card = _service.Latest.Graphics;
        Temperature.Set(card.Temperature, "°C");
        Load.Set(card.Load, "%");
        FanSpeed.Set(card.FanSpeed, "%");
        Power.Set(card.PowerWatts, "W");
        Core.Set(card.CoreClock, "MHz");
        foreach (var fan in _service.Latest.Fans)
        {
            if (BoardFans.FirstOrDefault(f => f.Id == fan.Id) is { } row)
            {
                row.Show(fan);
            }
            else
            {
                BoardFans.Add(new BoardFanRow(fan, _store));
                OnPropertyChanged(nameof(HasBoardFans));
            }
        }

        OnPropertyChanged(nameof(LiveTemperature));
        OnPropertyChanged(nameof(HeldBack));
        OnPropertyChanged(nameof(BoardNote));
    }

    private void AddProfile()
    {
        _store.Update(c =>
        {
            var copy = c.Current.Clone();
            copy.Id = Guid.NewGuid().ToString("N");
            var number = 1;
            while (c.Profiles.Any(p => p.Name == $"My profile {number}"))
            {
                number++;
            }

            copy.Name = $"My profile {number}";
            c.Profiles.Add(copy);
            c.Active = copy.Id;
        });
    }

    private async Task DeleteProfileAsync()
    {
        var profile = Edited;
        if (!profile.IsBuiltIn && await _confirm.ConfirmAsync($"Delete {profile.Name}?", "Games that use this profile go back to the one you chose for the desktop.", "Delete", isDestructive: true))
        {
            _store.Update(c => c.Profiles.RemoveAll(p => p.Id == profile.Id));
        }
    }

    private void Tune(Action<GraphicsTuning> change)
    {
        var before = _tuning.Clone();
        change(_tuning);
        _tuning.Normalize();
        if (!before.SameAs(_tuning))
        {
            foreach (var name in new[] { nameof(PowerLimit), nameof(CoreOffset), nameof(MemoryOffset), nameof(PowerText), nameof(CoreText), nameof(MemoryText), nameof(ApplyText), nameof(TuningNote) })
            {
                OnPropertyChanged(name);
            }

            Commands();
        }
    }

    private async Task ApplyAsync()
    {
        var tuning = _tuning.Clone();
        if (NeedsTest)
        {
            if (!await _confirm.ConfirmAsync("Test these clocks?",
                "Close your games and save your work first. The screen can flicker or freeze for a moment, and with clocks that are too high the PC can restart. avgstef remembers that and goes back to normal clocks.\n\nOverclocking is at your own risk and can affect the card's warranty.", "Start test"))
            {
                return;
            }

            await RunTestAsync(tuning, keep: true);
            return;
        }

        Keep(tuning);
        Message = "Saved in this profile.";
    }

    private async Task ResetAsync()
    {
        Message = null;
        Keep(new GraphicsTuning());
        await Task.Yield();
        Message = "Normal power and clocks.";
    }

    private void Decide(bool useAgain)
    {
        _service.AnswerDoubt(useAgain);
        Message = useAgain ? "Your clocks are used again." : "The card stays at its normal clocks. You can set and test new ones at any time.";
    }

    private void Keep(GraphicsTuning tuning) => _store.Update(c => c.Current.Graphics = tuning.Clone());

    private async Task RunTestAsync(GraphicsTuning tuning, bool keep)
    {
        if (IsTesting)
        {
            return;
        }

        using var stop = _test = new CancellationTokenSource();
        Testing();
        TestProgress = 0;
        Message = "Testing. The card runs at full load for one minute.";
        var wanted = keep || HasDoubt ? tuning : Edited.Graphics.Clone();
        try
        {
            var result = await _service.TestAsync(wanted, ShortTest, new Progress<double>(p => TestProgress = p * 100), stop.Token);
            _score = result.Passed ? result.Score : _score;
            if (result.Mistakes > 0 && HasDoubt)
            {
                _service.AnswerDoubt(useAgain: false);
            }

            _test = null;
            if (result.Passed && keep)
            {
                Keep(tuning);
                Message = "Passed. These clocks are saved in this profile. Games can still need a little less.";
            }
            else
            {
                Message = result.Passed ? "Passed without a mistake." : (result.Error ?? "The test failed.") + (keep ? " The old clocks are back." : string.Empty);
                ShowProfile();
            }
        }
        finally
        {
            _test = null;
            Testing();
        }
    }

    private void Testing()
    {
        OnPropertyChanged(nameof(IsTesting));
        OnPropertyChanged(nameof(ScoreText));
        Commands();
    }

    private void UseCurve(string? name)
    {
        _fan.Mode = FanMode.Curve;
        _fan.Curve = [.. name switch { "Quiet" => FanSetting.Quiet, "Cool" => FanSetting.Cool, _ => FanSetting.Balanced }];
        SaveFan();
    }

    private void SaveFan()
    {
        var fan = _fan.Clone();
        _store.Update(c => c.Current.Fan = fan);
    }

    private void Commands()
    {
        AddProfileCommand.NotifyCanExecuteChanged();
        DeleteProfileCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
        TestCommand.NotifyCanExecuteChanged();
        StopTestCommand.NotifyCanExecuteChanged();
        TestDoubtCommand.NotifyCanExecuteChanged();
        KeepDoubtCommand.NotifyCanExecuteChanged();
        DropDoubtCommand.NotifyCanExecuteChanged();
        ApplyProcessorCommand.NotifyCanExecuteChanged();
        ResetProcessorCommand.NotifyCanExecuteChanged();
    }

    private void LoadProcessor()
    {
        _cpu = _cpuSaved = _processor.Read();
        OnPropertyChanged(string.Empty);
        Commands();
    }

    private void Processor(ProcessorTuning tuning)
    {
        if (tuning != _cpu)
        {
            _cpu = tuning;
            foreach (var name in new[] { nameof(BoostIndex), nameof(MaxState), nameof(MaxStateText), nameof(ActiveCores), nameof(ActiveCoresText), nameof(Speed), nameof(SpeedText) })
            {
                OnPropertyChanged(name);
            }

            Commands();
        }
    }

    private void ApplyProcessor()
    {
        var before = _cpuSaved;
        var changed = new ProcessorTuning(
            _cpu.Boost != before.Boost ? _cpu.Boost : null,
            _cpu.MaxState != before.MaxState ? _cpu.MaxState : null,
            null,
            _cpu.ActiveCores != before.ActiveCores ? _cpu.ActiveCores : null,
            _cpu.Preference != before.Preference ? _cpu.Preference : null);
        if (_store.Current.ProcessorBefore is null)
        {
            _store.Update(c => c.ProcessorBefore = before);
        }

        var error = _processor.Write(changed);
        LoadProcessor();
        ProcessorMessage = error ?? "Saved in the active Windows power plan.";
    }

    private void ResetProcessor()
    {
        if (_store.Current.ProcessorBefore is { } before)
        {
            var error = _processor.Write(before);
            if (error is null)
            {
                _store.Update(c => c.ProcessorBefore = null);
            }

            LoadProcessor();
            ProcessorMessage = error ?? "Back to the values from before avgstef.";
        }
    }

    private async Task InstallDriverAsync()
    {
        if (await _confirm.ConfirmAsync("Install the fan driver?",
            "avgstef installs PawnIO, a signed driver by namazso that LibreHardwareMonitor and Fan Control also use. It lets programs with administrator rights reach the hardware.\n\nFACEIT Anti-Cheat currently blocks PawnIO, so you may not be able to play on FACEIT while it is installed. Other anti-cheats can follow. You can remove it here at any time.\n\nGraphics card control works without it.", "Install driver"))
        {
            await ChangeDriverAsync(true);
        }
    }

    private async Task RemoveDriverAsync()
    {
        if (await _confirm.ConfirmAsync("Remove the fan driver?", "Your motherboard fans go back to the BIOS. Other programs that use PawnIO, such as Fan Control, lose it as well.", "Remove driver", isDestructive: true))
        {
            await ChangeDriverAsync(false);
        }
    }

    private async Task ChangeDriverAsync(bool install)
    {
        _isDriverBusy = true;
        DriverMessage = install ? "Installing" : "Removing";
        InstallDriverCommand.NotifyCanExecuteChanged();
        RemoveDriverCommand.NotifyCanExecuteChanged();
        var error = await _service.ChangeDriverAsync(install);
        _isDriverBusy = false;
        BoardFans.Clear();
        DriverMessage = error ?? (install ? "Installed. Your fans show up in a moment." : "Removed. Restart the PC to unload it completely.");
        InstallDriverCommand.NotifyCanExecuteChanged();
        RemoveDriverCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(string.Empty);
    }
}
