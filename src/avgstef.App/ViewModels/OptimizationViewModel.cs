using avgstef.Core.Formatting;
using System.Collections.Specialized;
using System.Globalization;
using System.Collections.ObjectModel;
using System.IO;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Notifications;
using avgstef.Core.Optimization;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Optimization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

public sealed record ChangeRow(string Path, string Current, string Proposed, string WindowsDefault);

/// <summary>A preset card: Power Saver, Balanced, Gaming or Extreme Performance.</summary>
public sealed class TweakPresetOption : ObservableObject
{
    private bool _isSelected;

    public TweakPresetOption(TweakPreset preset, int count, Action<TweakPresetOption> select)
    {
        Preset = preset;
        Count = count;
        SelectCommand = new RelayCommand(() => select(this));
    }

    public TweakPreset Preset { get; }

    public string Name => TweakCatalog.PresetName(Preset);

    public string Description => TweakCatalog.PresetDescription(Preset);

    public int Count { get; }

    public string CountText => $"{Count.ToString(CultureInfo.CurrentCulture)} tweaks";

    public string IconKey => Preset switch
    {
        TweakPreset.PowerSaver => "Icon.Battery",
        TweakPreset.Balanced => "Icon.Sliders",
        TweakPreset.Gaming => "Icon.Gpu",
        _ => "Icon.Bolt",
    };

    public IRelayCommand SelectCommand { get; }

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>A one-time expert action (flush DNS, reset Winsock, …) with its caution and a run button.</summary>
public sealed class ExpertToolItem
{
    public ExpertToolItem(ExpertTool tool, IAsyncRelayCommand run)
    {
        Tool = tool ?? throw new ArgumentNullException(nameof(tool));
        RunCommand = run ?? throw new ArgumentNullException(nameof(run));
    }

    public ExpertTool Tool { get; }

    public string Name => Tool.Name;

    public string Description => Tool.Description;

    public string Caution => Tool.Caution;

    public bool HasCaution => Tool.HasCaution;

    public string ButtonText => Tool.ButtonText;

    public string? UndoHint => Tool.UndoHint is null ? null : $"Undo: “{Tool.UndoHint}”";

    public bool HasUndoHint => Tool.UndoHint is not null;

    public IAsyncRelayCommand RunCommand { get; }
}

/// <summary>One tweak with its live state, explanation and per-tweak undo.</summary>
public sealed class TweakItemViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isExpanded;

    public TweakItemViewModel(TweakStatus status, bool isElevated, IAsyncRelayCommand undo)
    {
        Status = status ?? throw new ArgumentNullException(nameof(status));
        IsElevated = isElevated;
        UndoCommand = undo ?? throw new ArgumentNullException(nameof(undo));
        ToggleDetailsCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        var rows = status.Tweak.Changes
            .Select(c => (Path: c.IsPattern ? c.DisplayPath + (c.Filter is null ? string.Empty : $"  [{c.Filter}]") : c.DisplayPath, Proposed: c.ValueText, c.WindowsDefault))
            .Concat(status.Tweak.SystemActions.Select(a => (Path: a.DisplayText, Proposed: a.DcValue is null ? a.Value : $"{a.Value} / {a.DcValue}", a.WindowsDefault)))
            .ToList();
        Changes = rows
            .Select((r, i) => new ChangeRow(r.Path, i < status.CurrentValues.Count ? status.CurrentValues[i] : "?", r.Proposed.Length == 0 ? "(removed)" : r.Proposed, r.WindowsDefault))
            .ToList();
    }

    public event EventHandler? SelectionChanged;

    public TweakStatus Status { get; }

    public TweakDefinition Tweak => Status.Tweak;

    public bool IsElevated { get; }

    public string Name => Tweak.Name;

    public string Category => Tweak.Category;

    public string Description => Tweak.Description;

    public string Benefit => Tweak.Benefit;

    public string Drawbacks => Tweak.Drawbacks;

    public string EffectText => Tweak.EffectText;

    /// <summary>The short caution shown beside expert tweaks.</summary>
    public string? Caution => Tweak.RetiredBecause is { } reason ? $"avgstef no longer offers this and recommends turning it off. {reason}" : Tweak.Caution;

    public bool HasCaution => Tweak.HasCaution;

    /// <summary>Expert tweaks are hidden until “Show expert tweaks” is on. Retired ones that are in use always show.</summary>
    public bool IsExpert => Tweak.HasCaution && !Tweak.IsRetired;

    public bool Matches(string search)
        => search.Length == 0
           || Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
           || Description.Contains(search, StringComparison.CurrentCultureIgnoreCase)
           || Category.Contains(search, StringComparison.CurrentCultureIgnoreCase)
           || Tweak.Changes.Any(c => c.ValueName.Contains(search, StringComparison.OrdinalIgnoreCase))
           || Tweak.SystemActions.Any(a => a.Target.Contains(search, StringComparison.OrdinalIgnoreCase));

    public string RiskText => $"{Tweak.Risk} risk";

    /// <summary>Severity name for SeverityToBrush.</summary>
    public string RiskSeverity => Tweak.Risk switch
    {
        RiskLevel.Low => "Success",
        RiskLevel.Medium => "Warning",
        _ => "Error",
    };

    public string LevelText => PresetsText;

    /// <summary>The presets that select this tweak, e.g. "Gaming · Extreme Performance", or "Manual only".</summary>
    public string PresetsText
    {
        get
        {
            var names = new[] { TweakPreset.PowerSaver, TweakPreset.Balanced, TweakPreset.Gaming, TweakPreset.ExtremePerformance }
                .Where(Tweak.IsIn)
                .Select(TweakCatalog.PresetName)
                .ToList();
            return Tweak.IsRetired ? "No longer offered" : Tweak.HasCaution ? "Expert · manual only" : names.Count == 0 ? "Manual only" : names.Count == 4 ? "All presets" : string.Join(" · ", names);
        }
    }

    public string CategoryIcon => Tweak.Category switch
    {
        "CPU & scheduling" => "Icon.Cpu",
        "GPU & graphics" => "Icon.Gpu",
        "Gaming" => "Icon.Gpu",
        "Power" => "Icon.Battery",
        "Memory & storage" => "Icon.Storage",
        "Network" => "Icon.Network",
        "Input" => "Icon.Sliders",
        "Privacy" => "Icon.Shield",
        "Services" => "Icon.Package",
        "File Explorer" => "Icon.Folder",
        "Start & search" => "Icon.Search",
        "Notifications" => "Icon.Bell",
        "Security" => "Icon.Shield",
        "Windows Update" => "Icon.Download",
        "Scheduled tasks" => "Icon.Clock",
        "Boot & timers" => "Icon.Clock",
        "Background apps" => "Icon.Package",
        "AI features" => "Icon.Sparkle",
        "Troubleshooting" => "Icon.Wrench",
        _ => "Icon.Monitor",
    };

    public bool IsApplied => Status.State == TweakState.Applied;

    public bool IsUnsupported => Status.State == TweakState.Unsupported;

    public string StateText => Status.State switch
    {
        TweakState.Applied => "Applied",
        TweakState.Partial => "Partly applied",
        TweakState.Unsupported => "Not available on this Windows",
        _ => "Not applied",
    };

    public bool RequiresAdministrator => Tweak.RequiresAdministrator;

    public bool NeedsElevation => RequiresAdministrator && !IsElevated;

    public bool CanSelect => !Tweak.IsRetired && !IsUnsupported && !IsApplied && !NeedsElevation;

    public bool CanUndo => Status.HasBackup;

    public string ReversibilityText => Status.HasBackup
        ? "Original values saved by avgstef: one-click undo."
        : IsApplied
            ? "Already set outside avgstef; no saved original to undo to."
            : "avgstef saves the original values before applying, so this can be undone.";

    public IReadOnlyList<ChangeRow> Changes { get; }

    public IAsyncRelayCommand UndoCommand { get; }

    public IRelayCommand ToggleDetailsCommand { get; }

    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value && CanSelect))
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}

/// <summary>
/// Optimization Center: presets select tweaks, nothing changes until the user reviews and confirms,
/// each change is verified, and every tweak applied by avgstef can be undone individually.
/// </summary>
public sealed class OptimizationViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
{
    private HeroStat[]? _heroStats;

    /// <summary>Live figures for the page hero; created on first use and kept up to date from this view model's own changes.</summary>
    public IReadOnlyList<HeroStat> HeroStats
    {
        get
        {
            if (_heroStats is null)
            {
                _heroStats =
                [
                new("Applied", "—", "Icon.Check"),
                new("Undoable", "—", "Icon.Restore"),
                new("Selected", "—", "Icon.Bolt"),
                new("Mode", "—", "Icon.Shield"),
                ];
                PropertyChanged += (_, _) => RefreshHeroStats();
                Tweaks.CollectionChanged += OnHeroCollectionChanged;
                RefreshHeroStats();
            }

            return _heroStats;
        }
    }

    private void OnHeroCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshHeroStats();

    private void RefreshHeroStats()
    {
        if (_heroStats is null)
        {
            return;
        }

        _heroStats[0].Value = HeroStat.Show($"{Tweaks.Count(t => t.IsApplied)}/{Tweaks.Count}");
        _heroStats[1].Value = HeroStat.Show(Tweaks.Count(t => t.CanUndo).ToString(CultureInfo.CurrentCulture));
        _heroStats[2].Value = HeroStat.Show(SelectedCount.ToString(CultureInfo.CurrentCulture));
        _heroStats[3].Value = HeroStat.Show(IsElevated ? "Admin" : "Standard");
    }

    private readonly TweakEngine _engine;
    private readonly IConfirmationService _confirm;
    private readonly IShellLauncher _launcher;
    private readonly IElevationService _elevation;
    private readonly IActivityLog _activity;
    private readonly INotificationService _notifications;
    private readonly ChangeSafetyService _safety;
    private readonly IExpertToolRunner? _expertTools;
    private bool _showExpert;
    private HashSet<string>? _scope;
    private string _searchText = string.Empty;

    private TweakPreset? _selectedPreset;
    private string _selectedCategory = AllCategories;
    private const string AllCategories = "All";
    private bool _isBusy;
    private string? _message;
    private bool _explorerRestartSuggested;

    public OptimizationViewModel(
        TweakEngine engine,
        IConfirmationService confirm,
        IShellLauncher launcher,
        IElevationService elevation,
        IActivityLog activity,
        INotificationService notifications,
        ChangeSafetyService safety,
        IExpertToolRunner? expertTools = null)
    {
        _expertTools = expertTools;
        _safety = safety ?? throw new ArgumentNullException(nameof(safety));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _elevation = elevation ?? throw new ArgumentNullException(nameof(elevation));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));

        ApplySelectedCommand = new AsyncRelayCommand(() => ApplySelectedAsync(), () => SelectedCount > 0 && !IsBusy);
        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        RestartExplorerCommand = new AsyncRelayCommand(RestartExplorerAsync);
        RestartAsAdminCommand = new AsyncRelayCommand(RestartAsAdminAsync);
        ClearSelectionCommand = new RelayCommand(ClearSelection);
        SelectVisibleCommand = new RelayCommand(SelectVisible);
        ExpertTools = (expertTools?.Tools ?? [])
            .Select(t =>
            {
                ExpertToolItem? item = null;
                item = new ExpertToolItem(t, new AsyncRelayCommand(() => RunExpertToolAsync(item!), () => !IsBusy));
                return item;
            })
            .ToList();
        Presets = new[] { TweakPreset.PowerSaver, TweakPreset.Balanced, TweakPreset.Gaming, TweakPreset.ExtremePerformance }
            .Select(p => new TweakPresetOption(p, TweakCatalog.ForPreset(p).Count(), o => SelectedPreset = o.Preset))
            .ToList();
    }

    public IReadOnlyList<TweakPresetOption> Presets { get; }

    /// <summary>
    /// Limits this instance to some categories (used by the Gaming page, which shows the gaming-related tweaks with the
    /// same presets, cautions and undo as Optimization). Call before the first load.
    /// </summary>
    public void UseScope(IEnumerable<string> categories)
    {
        _scope = new HashSet<string>(categories, StringComparer.Ordinal);
        OnPropertyChanged(nameof(IsScoped));
    }

    /// <summary>True on the Gaming page: one-time actions are left to the full list.</summary>
    public bool IsScoped => _scope is not null;

    private bool InScope(TweakDefinition tweak) => _scope is null || _scope.Contains(tweak.Category);

    /// <summary>One-time expert actions, shown with the expert tweaks.</summary>
    public IReadOnlyList<ExpertToolItem> ExpertTools { get; }

    /// <summary>Shows the expert tweaks (each with a caution) and one-time actions. Off by default.</summary>
    public bool ShowExpert
    {
        get => _showExpert;
        set
        {
            if (SetProperty(ref _showExpert, value))
            {
                if (!value)
                {
                    foreach (var tweak in Tweaks.Where(t => t.IsExpert))
                    {
                        tweak.IsSelected = false;
                    }
                }

                BuildCategories();
                RefreshVisible();
                OnPropertyChanged(nameof(ExpertSummary));
            }
        }
    }

    public string ExpertSummary => $"{Tweaks.Count(t => t.IsExpert)} expert tweaks and {ExpertTools.Count} one-time actions. Each has a caution, is never part of a preset, asks before it runs and can be undone.";

    /// <summary>Filters the list by name, description, category or registry value name.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RefreshVisible();
            }
        }
    }

    /// <summary>Opens the list at one tweak, wherever it is.</summary>
    public void Show(TweakDefinition tweak)
    {
        ArgumentNullException.ThrowIfNull(tweak);
        ShowExpert |= tweak.HasCaution;
        if (Categories.FirstOrDefault(c => c.Name == AllCategories) is { } all)
        {
            SelectCategory(all);
        }

        SearchText = tweak.Name;
    }

    /// <summary>Chooses exactly these tweaks, without applying them. They stay chosen until the page is left or they are applied.</summary>
    public async Task PickAsync(IReadOnlyCollection<string> ids)
    {
        _picked = ids ?? throw new ArgumentNullException(nameof(ids));
        SearchText = string.Empty;
        await LoadAsync();
    }

    private void ChoosePicked(IReadOnlyCollection<string> ids)
    {
        ShowExpert |= Tweaks.Any(t => t.HasCaution && ids.Contains(t.Tweak.Id));
        foreach (var tweak in Tweaks)
        {
            tweak.IsSelected = tweak.CanSelect && ids.Contains(tweak.Tweak.Id);
        }

        var left = Tweaks.Count(t => !t.CanSelect && ids.Contains(t.Tweak.Id));
        Message = $"{Amount.Of(SelectedCount, "tweak")} from the text chosen. Review and apply below.{(left == 0 ? string.Empty : $" {left} more {Amount.Is(left, "needs", "need")} administrator rights or a newer Windows.")}";
    }

    public bool HasNoVisibleTweaks => Tweaks.Count > 0 && VisibleTweaks.Count == 0;
    /// <summary>Category chips: "All" and every tweak category with its count.</summary>
    public ObservableCollection<DriverClassFilter> Categories { get; } = new();

    /// <summary>The tweaks in the selected category.</summary>
    public ObservableCollection<TweakItemViewModel> VisibleTweaks { get; } = new();

    public IRelayCommand ClearSelectionCommand { get; }

    public IRelayCommand SelectVisibleCommand { get; }

    /// <summary>Shown when the user turned on switches that avgstef no longer offers.</summary>
    public string? RetiredNote => Tweaks.Count(t => t.Tweak.IsRetired) switch
    {
        0 => null,
        1 => $"“{Tweaks.First(t => t.Tweak.IsRetired).Name}” takes protection away from this PC, so avgstef no longer offers it. You turned it on earlier. It is first in the list, with its undo.",
        var count => $"{count} switches you turned on earlier take protection away from this PC. avgstef no longer offers them. They are first in the list, with their undo.",
    };

    public string PresetSummary => _selectedPreset is { } preset
        ? $"{TweakCatalog.PresetName(preset)}: {Amount.Of(SelectedCount, "tweak")} selected. Already applied, unsupported and administrator-only tweaks are skipped."
        : "Pick a preset, or tick tweaks yourself. Nothing changes until you review and apply.";

    /// <summary>The category shown in the filter drop-down; setting it filters the list.</summary>
    public DriverClassFilter? SelectedCategoryFilter
    {
        get => Categories.FirstOrDefault(c => c.IsSelected);
        set
        {
            // The drop-down reports null while the list is rebuilt; keep the current category then.
            if (value is not null && value.Name != _selectedCategory)
            {
                SelectCategory(value);
            }
        }
    }

    private IReadOnlyCollection<string>? _picked;

    private void SelectCategory(DriverClassFilter filter)
    {
        _selectedCategory = filter.Name;
        foreach (var chip in Categories)
        {
            chip.IsSelected = chip == filter;
        }

        OnPropertyChanged(nameof(SelectedCategoryFilter));
        RefreshVisible();
    }

    private void RefreshVisible()
    {
        VisibleTweaks.Clear();
        var search = _searchText.Trim();
        foreach (var tweak in Tweaks.Where(t => (_showExpert || !t.IsExpert)
                                                && (_selectedCategory == AllCategories || t.Category == _selectedCategory)
                                                && t.Matches(search)))
        {
            VisibleTweaks.Add(tweak);
        }

        OnPropertyChanged(nameof(HasNoVisibleTweaks));
    }

    private void BuildCategories()
    {
        Categories.Clear();
        var shown = Tweaks.Where(t => _showExpert || !t.IsExpert).ToList();
        Categories.Add(new DriverClassFilter(AllCategories, shown.Count, SelectCategory));
        foreach (var category in TweakCatalog.Categories.Where(c => _scope is null || _scope.Contains(c)))
        {
            var count = shown.Count(t => t.Category == category);
            if (count > 0)
            {
                Categories.Add(new DriverClassFilter(category, count, SelectCategory));
            }
        }

        if (Categories.All(c => c.Name != _selectedCategory))
        {
            _selectedCategory = AllCategories;
        }

        foreach (var chip in Categories)
        {
            chip.IsSelected = chip.Name == _selectedCategory;
        }

        OnPropertyChanged(nameof(SelectedCategoryFilter));
    }

    private void ClearSelection()
    {
        _selectedPreset = null;
        foreach (var tweak in Tweaks)
        {
            tweak.IsSelected = false;
        }

        SyncPresetCards();
    }

    private void SelectVisible()
    {
        // Expert tweaks are only ever ticked one by one, never in bulk.
        foreach (var tweak in VisibleTweaks.Where(t => !t.IsExpert))
        {
            tweak.IsSelected = true;
        }
    }

    private void SyncPresetCards()
    {
        foreach (var option in Presets)
        {
            option.IsSelected = option.Preset == _selectedPreset;
        }

        OnPropertyChanged(nameof(SelectedPreset));
        OnPropertyChanged(nameof(PresetSummary));
    }

    public ObservableCollection<TweakItemViewModel> Tweaks { get; } = new();

    public IAsyncRelayCommand ApplySelectedCommand { get; }

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand RestartExplorerCommand { get; }

    public IAsyncRelayCommand RestartAsAdminCommand { get; }

    public bool IsElevated => _elevation.IsElevated;

    public bool ShowAdminBanner => !IsElevated && Tweaks.Any(t => t.RequiresAdministrator);

    public int SelectedCount => Tweaks.Count(t => t.IsSelected);

    public string Summary => Tweaks.Count == 0 ? string.Empty
        : $"{Tweaks.Count(t => t.IsApplied)} of {Tweaks.Count} applied · {Tweaks.Count(t => t.CanUndo)} can be undone";

    /// <summary>The chosen preset; selecting one ticks exactly the tweaks in it. Null when choosing manually.</summary>
    public TweakPreset? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            _selectedPreset = value;
            if (value is { } preset)
            {
                foreach (var tweak in Tweaks)
                {
                    tweak.IsSelected = tweak.Tweak.IsIn(preset);
                }
            }

            SyncPresetCards();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                ApplySelectedCommand.NotifyCanExecuteChanged();
                RefreshCommand.NotifyCanExecuteChanged();
                foreach (var tool in ExpertTools)
                {
                    tool.RunCommand.NotifyCanExecuteChanged();
                }
            }
        }
    }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public bool ExplorerRestartSuggested { get => _explorerRestartSuggested; private set => SetProperty(ref _explorerRestartSuggested, value); }

    public void OnNavigatedTo() => _ = LoadAsync();

    public void OnNavigatedFrom() => _picked = null;

    internal async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var statuses = await _engine.GetStatusAsync(TweakCatalog.All.Where(InScope).ToList());
            var elevated = IsElevated;
            Tweaks.Clear();

            // A retired tweak only matters to people who turned it on with avgstef, because only they can undo it here.
            foreach (var status in statuses.Where(s => !s.Tweak.IsRetired || s.HasBackup).OrderByDescending(s => s.Tweak.IsRetired))
            {
                TweakItemViewModel? item = null;
                item = new TweakItemViewModel(status, elevated, new AsyncRelayCommand(() => UndoAsync(item!)));
                item.SelectionChanged += (_, _) => OnSelectionChanged();
                Tweaks.Add(item);
            }

            _selectedPreset = null;
            SyncPresetCards();
            BuildCategories();
            RefreshVisible();
            OnPropertyChanged(nameof(ShowAdminBanner));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(ExpertSummary));
            OnPropertyChanged(nameof(RetiredNote));
            OnSelectionChanged();
            if (_picked is { } picked)
            {
                ChoosePicked(picked);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Data.Common.DbException)
        {
            Message = "Tweak status could not be read: " + PlainError.Explain(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <param name="trial">When set, the question says that the changes go back by themselves.</param>
    /// <returns>The ids of the tweaks that were applied, or null when nothing was chosen or the answer was no.</returns>
    internal async Task<IReadOnlyList<string>?> ApplySelectedAsync(DateTimeOffset? trial = null)
    {
        var selected = Tweaks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
        {
            return null;
        }

        var list = string.Join("\n", selected.Select(t => "• " + t.Name));
        var risky = selected.Any(t => t.Tweak.Risk != RiskLevel.Low) ? "\n\nSome of these are medium or high risk; read their drawbacks first." : string.Empty;
        var experts = selected.Where(t => t.HasCaution).ToList();
        var cautions = experts.Count == 0 ? string.Empty
            : "\n\nCaution:\n" + string.Join("\n", experts.Select(t => $"⚠ {t.Name}: {t.Caution}"));
        if (!await _confirm.ConfirmAsync(
                (selected.Count == 1 ? $"{(trial is null ? "Apply" : "Try")} “{selected[0].Name}”" : $"{(trial is null ? "Apply" : "Try")} {selected.Count} tweaks") + (trial is null ? "?" : " until tomorrow?"),
                $"{list}\n\navgstef saves the current values first, checks each change after writing it, and you can undo every tweak here.{(trial is { } end ? $"\n\nThey go back by themselves on {end:dddd} at {end:HH:mm}, also when avgstef is closed until then. To keep them, press Keep in Care, Changes." : string.Empty)}{risky}{cautions}",
                experts.Count > 0 ? "I understand, apply" : trial is null ? "Apply" : "Try",
                isDestructive: experts.Count > 0))
        {
            return null;
        }

        _picked = null;
        IsBusy = true;
        var succeeded = new List<string>();
        var failures = new List<string>();
        string? safetyNote;
        try
        {
            Message = "Preparing a restore point…";
            safetyNote = await _safety.BeforeChangeAsync("avgstef: before applying tweaks");
            if (safetyNote is not null)
            {
                _activity.Record(ActivitySeverity.Info, "Restore point", safetyNote);
            }

            foreach (var item in selected)
            {
                var result = await _engine.ApplyAsync(item.Tweak);
                _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, result.Succeeded ? $"Applied: {item.Name}" : $"Not applied: {item.Name}", result.Message);
                if (result.Succeeded)
                {
                    succeeded.Add(item.Tweak.Id);
                    ExplorerRestartSuggested |= item.Tweak.Effect == TweakEffect.ExplorerRestart;
                }
                else
                {
                    failures.Add($"{item.Name}: {result.Message}");
                }
            }
        }
        finally
        {
            IsBusy = false;
        }

        Message = (failures.Count == 0 ? $"{Amount.Of(succeeded.Count, "tweak")} applied and verified." : string.Join("\n", failures))
                  + (safetyNote is null ? string.Empty : "\n" + safetyNote);
        _notifications.Post(
            failures.Count == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning,
            failures.Count == 0 ? "Tweaks applied" : $"{Amount.Of(failures.Count, "tweak")} {Amount.Is(failures.Count, "was", "were")} not applied",
            failures.Count == 0 ? $"{Amount.Of(succeeded.Count, "change")} applied and verified. Each can be undone in Tune, All tweaks." : string.Join(" ", failures));
        await LoadAsync();
        return succeeded;
    }

    internal async Task UndoAsync(TweakItemViewModel item)
    {
        if (!await _confirm.ConfirmAsync($"Undo “{item.Name}”?", "The values saved before avgstef changed this setting will be written back and checked.", "Undo"))
        {
            return;
        }

        var result = await _engine.RevertAsync(item.Tweak);
        _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, $"Undo: {item.Name}", result.Message);
        _notifications.Post(result.Succeeded ? NotificationSeverity.Success : NotificationSeverity.Error, result.Succeeded ? "Tweak undone" : "Undo failed", result.Message);
        ExplorerRestartSuggested |= result.Succeeded && item.Tweak.Effect == TweakEffect.ExplorerRestart;
        Message = result.Message;
        await LoadAsync();
    }

    internal async Task RunExpertToolAsync(ExpertToolItem item)
    {
        if (_expertTools is null)
        {
            return;
        }

        var tool = item.Tool;
        var caution = tool.HasCaution ? $"\n\n⚠ {tool.Caution}" : string.Empty;
        var undo = tool.UndoHint is null ? string.Empty : $"\n\nTo reverse it later, use “{tool.UndoHint}”.";
        if (!await _confirm.ConfirmAsync($"{tool.Name}?", $"{tool.Description}{caution}{undo}", tool.HasCaution ? "I understand, run it" : tool.ButtonText, tool.IsDestructive))
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (tool.IsDestructive)
            {
                var note = await _safety.BeforeChangeAsync($"avgstef: before {tool.Name}");
                if (note is not null)
                {
                    _activity.Record(ActivitySeverity.Info, "Restore point", note);
                }
            }

            var result = await _expertTools.RunAsync(tool.Id);
            _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, tool.Name, result.Message);
            _notifications.Post(result.Succeeded ? NotificationSeverity.Success : NotificationSeverity.Error, tool.Name, result.Message);
            Message = result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestartExplorerAsync()
    {
        if (!await _confirm.ConfirmAsync("Restart Explorer?", "The taskbar and desktop restart, and open File Explorer windows close. Your apps keep running.", "Restart Explorer"))
        {
            return;
        }

        var result = await Task.Run(_launcher.RestartExplorer);
        Message = result.Message;
        if (result.Succeeded)
        {
            ExplorerRestartSuggested = false;
        }
    }

    private async Task RestartAsAdminAsync()
    {
        if (!await _confirm.ConfirmAsync("Restart avgstef as administrator?", "Windows will ask for permission. avgstef closes and opens again with administrator rights; nothing is changed until you apply tweaks.", "Restart"))
        {
            return;
        }

        var result = _elevation.RestartElevated();
        if (!result.Succeeded)
        {
            Message = result.Message;
        }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(PresetSummary));
        ApplySelectedCommand.NotifyCanExecuteChanged();
    }
}
