using avgstef.Core.Formatting;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Debloat;
using avgstef.Core.Notifications;
using avgstef.Core.SystemInfo;
using avgstef.Infrastructure.Software;
using avgstef.Modules.Debloat;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public sealed class DebloatItemViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isMatch = true;
    private string? _logoPath;
    private string? _manifestName;

    public DebloatItemViewModel(DebloatCandidate candidate)
    {
        Candidate = candidate ?? throw new ArgumentNullException(nameof(candidate));
    }

    public event EventHandler? SelectionChanged;

    public DebloatCandidate Candidate { get; }

    /// <summary>avgstef's name for recommended apps; otherwise the app's own name from its manifest, or a tidied package name.</summary>
    public string DisplayName => Candidate.Recommendation?.DisplayName ?? _manifestName ?? AppxLogoResolver.FriendlyName(Candidate.Package.Name);

    /// <summary>The app's own logo from its install folder, when one was found.</summary>
    public string? LogoPath { get => _logoPath; private set => SetProperty(ref _logoPath, value); }

    public bool HasLogo => _logoPath is not null;

    public string Initial => DisplayName.Length > 0 ? DisplayName[..1].ToUpperInvariant() : "?";

    /// <summary>False when the search box filters this app out.</summary>
    public bool IsMatch { get => _isMatch; set => SetProperty(ref _isMatch, value); }

    public void ApplyAppearance(AppxAppearance appearance)
    {
        _manifestName = appearance.DisplayName;
        LogoPath = appearance.LogoPath;
        OnPropertyChanged(nameof(HasLogo));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Initial));
    }

    public bool Matches(string query)
        => query.Length == 0
           || DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
           || Candidate.Package.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
           || Category.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    public string PackageName => Candidate.Package.Name;

    public string Category => Candidate.Recommendation?.Category ?? "Other";

    public string Note => Candidate.Recommendation?.Note ?? "Not on avgstef's list. Remove it only if you know you don't need it.";

    public string LevelText => Candidate.Recommendation is { } r ? r.Level.ToString() : "Not recommended";

    public string LevelSeverity => Candidate.Recommendation?.Level switch
    {
        BloatLevel.Minimal => "Success",
        BloatLevel.Balanced => "Info",
        BloatLevel.Aggressive => "Warning",
        _ => "Warning",
    };

    public string? ProtectionReason => Candidate.ProtectionReason;

    public bool CanSelect => !Candidate.IsProtected;

    /// <summary>Clicking anywhere on the row ticks or unticks it.</summary>
    public IRelayCommand ToggleCommand => _toggleCommand ??= new RelayCommand(() => IsSelected = !IsSelected);

    private IRelayCommand? _toggleCommand;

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

public sealed class RemovedAppViewModel
{
    public RemovedAppViewModel(AppRemovalRecord record, IAsyncRelayCommand restore)
    {
        Record = record ?? throw new ArgumentNullException(nameof(record));
        RestoreCommand = restore ?? throw new ArgumentNullException(nameof(restore));
    }

    public AppRemovalRecord Record { get; }

    public string DisplayName => Record.DisplayName;

    public string Detail => $"Removed {Record.Timestamp.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}";

    public IAsyncRelayCommand RestoreCommand { get; }
}

/// <summary>
/// Debloating Center: recommends preinstalled apps to remove by preset, protects essential packages, removes only
/// what the user confirms (for their own account), verifies each removal, and keeps a restorable list.
/// </summary>
public sealed class DebloatViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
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
                new("Suggested", "—", "Icon.Trash"),
                new("Protected", "—", "Icon.Shield"),
                new("Removed", "—", "Icon.Restore"),
                new("Selected", "—", "Icon.Check"),
                ];
                PropertyChanged += (_, _) => RefreshHeroStats();
                Recommended.CollectionChanged += OnHeroCollectionChanged;
                Protected.CollectionChanged += OnHeroCollectionChanged;
                Removed.CollectionChanged += OnHeroCollectionChanged;
                Others.CollectionChanged += OnHeroCollectionChanged;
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

        _heroStats[0].Value = HeroStat.Show(Recommended.Count.ToString(CultureInfo.CurrentCulture));
        _heroStats[1].Value = HeroStat.Show(Protected.Count.ToString(CultureInfo.CurrentCulture));
        _heroStats[2].Value = HeroStat.Show(Removed.Count.ToString(CultureInfo.CurrentCulture));
        _heroStats[3].Value = HeroStat.Show(SelectedCount.ToString(CultureInfo.CurrentCulture));
    }

    public const string StoreLink = "ms-windows-store://home";

    private readonly DebloatService _service;
    private readonly IConfirmationService _confirm;
    private readonly IActivityLog _activity;
    private readonly INotificationService _notifications;
    private readonly IShellLauncher _launcher;
    private readonly ILogger<DebloatViewModel> _logger;
    private readonly ChangeSafetyService _safety;

    private BloatLevel? _selectedPreset;
    private bool _isBusy;
    private string? _progressText;
    private string? _message;
    private bool _showOthers;
    private bool _showProtected;
    private bool _loaded;

    public DebloatViewModel(
        DebloatService service,
        IConfirmationService confirm,
        IActivityLog activity,
        INotificationService notifications,
        IShellLauncher launcher,
        ILogger<DebloatViewModel> logger,
        ChangeSafetyService safety)
    {
        _safety = safety ?? throw new ArgumentNullException(nameof(safety));
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !IsBusy);
        RemoveSelectedCommand = new AsyncRelayCommand(RemoveSelectedAsync, () => SelectedCount > 0 && !IsBusy);
        OpenStoreCommand = new RelayCommand(() => _launcher.OpenUri(StoreLink));
        ToggleOthersCommand = new RelayCommand(() => ShowOthers = !ShowOthers);
        ToggleProtectedCommand = new RelayCommand(() => ShowProtected = !ShowProtected);
    }

    public ObservableCollection<DebloatItemViewModel> Recommended { get; } = new();

    public ObservableCollection<DebloatItemViewModel> Others { get; } = new();

    public ObservableCollection<DebloatItemViewModel> Protected { get; } = new();

    public ObservableCollection<RemovedAppViewModel> Removed { get; } = new();

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand RemoveSelectedCommand { get; }

    public IRelayCommand OpenStoreCommand { get; }

    public IRelayCommand ToggleOthersCommand { get; }

    public IRelayCommand ToggleProtectedCommand { get; }

    public BloatLevel? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (SetProperty(ref _selectedPreset, value) && value is { } level)
            {
                foreach (var item in Recommended)
                {
                    item.IsSelected = item.Candidate.Recommendation!.Level <= level;
                }

                foreach (var item in Others)
                {
                    item.IsSelected = false;
                }
            }
        }
    }

    public int SelectedCount => Recommended.Count(i => i.IsSelected) + Others.Count(i => i.IsSelected);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.NotifyCanExecuteChanged();
                RemoveSelectedCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? ProgressText { get => _progressText; private set => SetProperty(ref _progressText, value); }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public bool ShowOthers { get => _showOthers; set => SetProperty(ref _showOthers, value); }

    public bool ShowProtected { get => _showProtected; set => SetProperty(ref _showProtected, value); }

    public string OthersHeader => $"Other removable apps ({Others.Count})";

    public string ProtectedHeader => $"Protected by avgstef ({Protected.Count})";

    public void OnNavigatedTo()
    {
        if (!_loaded)
        {
            _ = LoadAsync();
        }
    }

    public void OnNavigatedFrom()
    {
    }

    internal async Task LoadAsync()
    {
        IsBusy = true;
        ProgressText = "Reading installed Store apps…";
        try
        {
            var candidates = await _service.AnalyzeAsync();
            Fill(Recommended, candidates.Where(c => c.IsRecommended));
            Fill(Others, candidates.Where(c => !c.IsRecommended && !c.IsProtected));
            Fill(Protected, candidates.Where(c => c.IsProtected));
            ApplySearch();
            _ = LoadAppearanceAsync(Recommended.Concat(Others).Concat(Protected).ToList());
            await LoadRemovedAsync();
            _loaded = true;
            _selectedPreset = null;
            OnPropertyChanged(nameof(SelectedPreset));
            OnPropertyChanged(nameof(OthersHeader));
            OnPropertyChanged(nameof(ProtectedHeader));
            Message = Recommended.Count == 0 ? "None of the apps avgstef recommends removing are installed." : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            _logger.LogError(ex, "Analyzing Store apps failed");
            Message = "Installed Store apps could not be read: " + PlainError.Explain(ex);
        }
        finally
        {
            ProgressText = null;
            IsBusy = false;
            OnSelectionChanged();
        }
    }

    internal async Task RemoveSelectedAsync()
    {
        var selected = Recommended.Concat(Others).Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        var names = string.Join("\n", selected.Take(12).Select(i => "• " + i.DisplayName)) + (selected.Count > 12 ? $"\n• and {selected.Count - 12} more" : string.Empty);
        var unlisted = selected.Any(i => i.Candidate.Recommendation is null)
            ? "\n\nSome selected apps are not on avgstef's list; make sure you don't need them."
            : string.Empty;
        if (!await _confirm.ConfirmAsync(
                selected.Count == 1 ? $"Remove {selected[0].DisplayName}?" : $"Remove {selected.Count} apps?",
                $"{names}\n\nThey are removed for your Windows account only. You can restore them here while their files remain on the PC, or reinstall them from the Microsoft Store.{unlisted}",
                "Remove",
                isDestructive: true))
        {
            return;
        }

        IsBusy = true;
        var removed = 0;
        var failures = new List<string>();
        string? safetyNote;
        try
        {
            ProgressText = "Preparing a restore point…";
            safetyNote = await _safety.BeforeChangeAsync("avgstef: before removing apps");
            if (safetyNote is not null)
            {
                _activity.Record(ActivitySeverity.Info, "Restore point", safetyNote);
            }

            for (var i = 0; i < selected.Count; i++)
            {
                var item = selected[i];
                ProgressText = $"Removing {item.DisplayName} ({i + 1} of {selected.Count})…";
                var result = await _service.RemoveAsync(item.Candidate);
                _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, $"Remove app: {item.DisplayName}", result.Message);
                if (result.Succeeded)
                {
                    removed++;
                }
                else
                {
                    failures.Add(result.Message);
                }
            }
        }
        finally
        {
            ProgressText = null;
            IsBusy = false;
        }

        Message = (failures.Count == 0 ? $"{Amount.Of(removed, "app")} removed and verified." : string.Join("\n", failures))
                  + (safetyNote is null ? string.Empty : "\n" + safetyNote);
        _notifications.Post(
            failures.Count == 0 ? NotificationSeverity.Success : NotificationSeverity.Warning,
            failures.Count == 0 ? "Apps removed" : $"{Amount.Of(failures.Count, "app")} {Amount.Is(failures.Count, "was", "were")} not removed",
            failures.Count == 0 ? $"{Amount.Of(removed, "app")} removed and verified. They can be restored in Tune, Preinstalled apps." : string.Join(" ", failures));
        await LoadAsync();
    }

    internal async Task RestoreAsync(RemovedAppViewModel item)
    {
        IsBusy = true;
        ProgressText = $"Restoring {item.DisplayName}…";
        try
        {
            var result = await _service.RestoreAsync(item.Record);
            _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Error, $"Restore app: {item.DisplayName}", result.Message);
            _notifications.Post(result.Succeeded ? NotificationSeverity.Success : NotificationSeverity.Error, result.Succeeded ? "App restored" : "Restore failed", result.Message);
            Message = result.Message;
        }
        finally
        {
            ProgressText = null;
            IsBusy = false;
        }

        await LoadAsync();
    }

    private async Task LoadRemovedAsync()
    {
        try
        {
            var records = await _service.GetRemovedAsync();
            Removed.Clear();
            foreach (var record in records)
            {
                RemovedAppViewModel? vm = null;
                vm = new RemovedAppViewModel(record, new AsyncRelayCommand(() => RestoreAsync(vm!)));
                Removed.Add(vm);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Data.Common.DbException)
        {
            _logger.LogError(ex, "Could not read removed apps");
        }
    }

    private void Fill(ObservableCollection<DebloatItemViewModel> target, IEnumerable<DebloatCandidate> candidates)
    {
        target.Clear();
        foreach (var candidate in candidates)
        {
            var item = new DebloatItemViewModel(candidate);
            item.SelectionChanged += (_, _) => OnSelectionChanged();
            target.Add(item);
        }
    }

    private string _searchText = string.Empty;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                ApplySearch();
            }
        }
    }

    public string PresetDescription => SelectedPreset switch
    {
        BloatLevel.Minimal => "Minimal: ads, trials and promoted games that Windows installs without asking.",
        BloatLevel.Balanced => "Balanced: Minimal plus Microsoft apps most people never open.",
        BloatLevel.Aggressive => "Aggressive: also apps some people use, such as Clipchamp, Maps or Weather. Check the list first.",
        _ => "Pick a preset or tick apps yourself. Logos and names come from each app's own files.",
    };

    private void ApplySearch()
    {
        var query = _searchText.Trim();
        foreach (var item in Recommended.Concat(Others).Concat(Protected))
        {
            item.IsMatch = item.Matches(query);
        }

        if (query.Length > 0 && Others.Any(i => i.IsMatch) && !ShowOthers)
        {
            ShowOthers = true;
        }
    }

    /// <summary>Reads each app's manifest for its logo and name in the background, then updates the list.</summary>
    private async Task LoadAppearanceAsync(IReadOnlyList<DebloatItemViewModel> items)
    {
        try
        {
            var looks = await Task.Run(() => items.Select(i => AppxLogoResolver.Resolve(i.Candidate.Package.InstallLocation)).ToList());
            for (var i = 0; i < items.Count; i++)
            {
                items[i].ApplyAppearance(looks[i]);
            }

            ApplySearch();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogDebug(ex, "Reading app logos failed");
        }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(PresetDescription));
        OnPropertyChanged(nameof(SelectedCount));
        RemoveSelectedCommand.NotifyCanExecuteChanged();
    }
}
