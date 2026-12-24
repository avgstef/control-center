using avgstef.Core.Formatting;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using avgstef.App.Services;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Notifications;
using avgstef.Core.Optimization;
using avgstef.Core.Personalization;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Personalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

public sealed class OptionChoiceViewModel : ObservableObject
{
    private bool _isSelected;

    public OptionChoiceViewModel(WindowsOptionChoice choice, IRelayCommand select)
    {
        Choice = choice;
        SelectCommand = select;
    }

    public WindowsOptionChoice Choice { get; }

    public string Label => Choice.Label;

    public bool IsWindowsDefault => Choice.IsWindowsDefault;

    public string ToolTip => Choice.IsWindowsDefault ? $"{Choice.Label} (Windows default)" : Choice.Label;

    public IRelayCommand SelectCommand { get; }

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class WindowsOptionViewModel : ObservableObject
{
    private string? _current;

    public WindowsOptionViewModel(WindowsOption option, Func<WindowsOptionViewModel, WindowsOptionChoice, Task> apply)
    {
        Option = option;
        Choices = option.Choices
            .Select(c => new OptionChoiceViewModel(c, new AsyncRelayCommand(() => apply(this, c))))
            .ToList();
        _on = Choices.FirstOrDefault(c => c.Choice.Id is "on" or "show");
        _off = Choices.FirstOrDefault(c => c.Choice.Id is "off" or "hide");
    }

    private readonly OptionChoiceViewModel? _on;
    private readonly OptionChoiceViewModel? _off;

    public WindowsOption Option { get; }

    /// <summary>Two choices that mean yes and no are a switch; everything else keeps its buttons.</summary>
    public bool IsSwitch => Choices.Count == 2 && _on is not null && _off is not null;

    /// <summary>Writing asks Windows; the switch then shows what Windows really has.</summary>
    public bool IsOn
    {
        get => _on?.IsSelected == true;
        set
        {
            if (IsSwitch && value != IsOn)
            {
                (value ? _on! : _off!).SelectCommand.Execute(null);
                OnPropertyChanged();
            }
        }
    }

    public string Title => Option.Title;

    public string Description => Option.Description;

    public string? Note => Option.Note;

    public string IconKey => Option.IconKey;

    public string? EffectText => Option.Effect == TweakEffect.Immediate ? null : "Explorer restart needed";

    public IReadOnlyList<OptionChoiceViewModel> Choices { get; }

    public string? Current
    {
        get => _current;
        set
        {
            if (SetProperty(ref _current, value))
            {
                foreach (var choice in Choices)
                {
                    choice.IsSelected = choice.Choice.Id == value;
                }

                OnPropertyChanged(nameof(IsOn));
                OnPropertyChanged(nameof(IsCustom));
                OnPropertyChanged(nameof(IsDefault));
            }
        }
    }

    /// <summary>The registry holds a value avgstef does not offer (set by another tool or a newer Windows).</summary>
    public bool IsCustom => _current is null;

    public bool IsDefault => _current is not null && Option.FindChoice(_current)?.IsWindowsDefault == true;
}

public sealed class OptionGroupViewModel(string title, string iconKey, IReadOnlyList<WindowsOptionViewModel> options)
{
    public string Title { get; } = title;

    public string IconKey { get; } = iconKey;

    public IReadOnlyList<WindowsOptionViewModel> Options { get; } = options;
}

public sealed class ProfileItemViewModel
{
    public ProfileItemViewModel(PersonalizationProfile profile, IAsyncRelayCommand apply, IAsyncRelayCommand export, IAsyncRelayCommand? delete)
    {
        Profile = profile;
        ApplyCommand = apply;
        ExportCommand = export;
        DeleteCommand = delete;
    }

    public PersonalizationProfile Profile { get; }

    public string Name => Profile.Name;

    public string Detail
    {
        get
        {
            var parts = new List<string> { $"{Amount.Of(Profile.Choices.Count, "setting")}" };
            if (Profile.Wallpaper is not null)
            {
                parts.Add("wallpaper");
            }

            if (!Profile.IsBuiltIn)
            {
                parts.Add(Profile.Created.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
            }

            return string.Join(" · ", parts);
        }
    }

    public string Description => Profile.Description;

    public bool IsBuiltIn => Profile.IsBuiltIn;

    public string IconKey => Profile.IsBuiltIn ? "Icon.Sparkle" : "Icon.Brush";

    public IAsyncRelayCommand ApplyCommand { get; }

    public IAsyncRelayCommand ExportCommand { get; }

    public IAsyncRelayCommand? DeleteCommand { get; }

    public bool CanDelete => DeleteCommand is not null;
}

/// <summary>
/// Windows Personalization: theme, taskbar, Start, File Explorer and desktop options, the wallpaper, and profiles.
/// Choices apply immediately (they are per-user and reversible) with an Undo; profiles are reviewed before they apply.
/// </summary>
public sealed class PersonalizationViewModel : ObservableObject, IPageLifecycle, IHasHeroStats
{
    private const string ProfileFilter = "avgstef profile (*.avgstef-profile.json)|*.avgstef-profile.json|JSON files (*.json)|*.json";

    private readonly PersonalizationService _service;
    private readonly IConfirmationService _confirm;
    private readonly IFileDialogService _files;
    private readonly IShellLauncher _launcher;
    private readonly IActivityLog _activity;
    private readonly INotificationService _notifications;
    private readonly ILogger<PersonalizationViewModel> _logger;
    private readonly List<WindowsOptionViewModel> _allOptions = [];
    private readonly HeroStat[] _heroStats =
    [
        new("Windows mode", "—", "Icon.Monitor"),
        new("Taskbar", "—", "Icon.Dashboard"),
        new("Changed from default", "—", "Icon.Sliders"),
        new("Profiles", "—", "Icon.Brush"),
    ];

    private bool _isBusy;
    private string? _message;
    private string? _wallpaper;
    private bool _explorerRestartSuggested;
    private bool _canUndo;
    private string _newProfileName = string.Empty;

    public PersonalizationViewModel(
        PersonalizationService service,
        IConfirmationService confirm,
        IFileDialogService files,
        IShellLauncher launcher,
        IActivityLog activity,
        INotificationService notifications,
        ILogger<PersonalizationViewModel> logger)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        Groups = _service.Options
            .GroupBy(o => o.Category)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var options = g.Select(o => new WindowsOptionViewModel(o, ApplyChoiceAsync)).ToList();
                _allOptions.AddRange(options);
                return new OptionGroupViewModel(WindowsOptionCatalog.CategoryTitle(g.Key), WindowsOptionCatalog.CategoryIcon(g.Key), options);
            })
            .ToList();

        UndoCommand = new AsyncRelayCommand(UndoAsync, () => CanUndo && !IsBusy);
        RefreshCommand = new RelayCommand(Refresh, () => !IsBusy);
        ChooseWallpaperCommand = new AsyncRelayCommand(ChooseWallpaperAsync, () => !IsBusy);
        SaveProfileCommand = new AsyncRelayCommand(SaveProfileAsync, () => !IsBusy);
        ImportProfileCommand = new AsyncRelayCommand(ImportProfileAsync, () => !IsBusy);
        RestartExplorerCommand = new AsyncRelayCommand(RestartExplorerAsync);
        OpenWindowsSettingsCommand = new RelayCommand(() => ShowResult(_launcher.Launch(SystemTool.PersonalizationSettings)));
    }

    public IReadOnlyList<OptionGroupViewModel> Groups { get; }

    public ObservableCollection<ProfileItemViewModel> Profiles { get; } = [];

    public IReadOnlyList<HeroStat> HeroStats => _heroStats;

    public IAsyncRelayCommand UndoCommand { get; }

    public IRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand ChooseWallpaperCommand { get; }

    public IAsyncRelayCommand SaveProfileCommand { get; }

    public IAsyncRelayCommand ImportProfileCommand { get; }

    public IAsyncRelayCommand RestartExplorerCommand { get; }

    public IRelayCommand OpenWindowsSettingsCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommands();
            }
        }
    }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public string? Wallpaper
    {
        get => _wallpaper;
        private set
        {
            if (SetProperty(ref _wallpaper, value))
            {
                OnPropertyChanged(nameof(WallpaperName));
            }
        }
    }

    public string WallpaperName => _wallpaper is null ? "No wallpaper image (solid colour or slideshow)" : Path.GetFileName(_wallpaper);

    public bool ExplorerRestartSuggested { get => _explorerRestartSuggested; private set => SetProperty(ref _explorerRestartSuggested, value); }

    public bool CanUndo
    {
        get => _canUndo;
        private set
        {
            if (SetProperty(ref _canUndo, value))
            {
                UndoCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string NewProfileName { get => _newProfileName; set => SetProperty(ref _newProfileName, value ?? string.Empty); }

    public void OnNavigatedTo()
    {
        Refresh();
        _ = LoadProfilesAsync();
    }

    public void OnNavigatedFrom()
    {
    }

    private void Refresh()
    {
        foreach (var option in _allOptions)
        {
            try
            {
                option.Current = _service.ReadCurrent(option.Option);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                _logger.LogWarning(ex, "Could not read {Option}", option.Option.Id);
                option.Current = null;
            }
        }

        Wallpaper = _service.CurrentWallpaper();
        CanUndo = _service.HasUndo;
        UpdateHero();
    }

    private void UpdateHero()
    {
        string Label(string id) => _allOptions.FirstOrDefault(o => o.Option.Id == id) is { } o
            ? o.Option.FindChoice(o.Current)?.Label ?? "Custom"
            : "—";

        _heroStats[0].Value = Label("theme.windows");
        _heroStats[1].Value = _allOptions.Any(o => o.Option.Id == "taskbar.alignment") ? Label("taskbar.alignment") : Label("taskbar.search");
        _heroStats[2].Value = _allOptions.Count(o => !o.IsDefault).ToString(CultureInfo.CurrentCulture);
        _heroStats[3].Value = Profiles.Count.ToString(CultureInfo.CurrentCulture);
    }

    internal async Task ApplyChoiceAsync(WindowsOptionViewModel option, WindowsOptionChoice choice)
    {
        if (IsBusy || option.Current == choice.Id)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _service.ApplyChoiceAsync(option.Option.Id, choice.Id);
            Report(result, $"{option.Title} set to {choice.Label}.");
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private async Task UndoAsync()
    {
        IsBusy = true;
        try
        {
            var result = await _service.UndoLastAsync();
            Report(result, "Your last change was undone.");
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private async Task ChooseWallpaperAsync()
    {
        var path = _files.PickFile("Choose a wallpaper", "Images (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp");
        if (path is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _service.SetWallpaperAsync(path);
            Report(result, "Wallpaper changed.");
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    // ------------------------------------------------------------------ Profiles

    private async Task LoadProfilesAsync()
    {
        IReadOnlyList<PersonalizationProfile> saved;
        try
        {
            saved = await _service.ListSavedAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not list profiles");
            saved = [];
        }

        Profiles.Clear();
        foreach (var profile in saved)
        {
            Profiles.Add(CreateItem(profile));
        }

        foreach (var profile in _service.BuiltInProfiles)
        {
            Profiles.Add(CreateItem(profile));
        }

        UpdateHero();
    }

    private ProfileItemViewModel CreateItem(PersonalizationProfile profile)
        => new(
            profile,
            new AsyncRelayCommand(() => ApplyProfileAsync(profile)),
            new AsyncRelayCommand(() => ExportProfileAsync(profile)),
            profile.IsBuiltIn ? null : new AsyncRelayCommand(() => DeleteProfileAsync(profile)));

    internal async Task ApplyProfileAsync(PersonalizationProfile profile)
    {
        var differences = _service.Compare(profile);
        if (differences.Count == 0)
        {
            Message = $"Your PC already matches “{profile.Name}”.";
            return;
        }

        var text = new StringBuilder("These settings will change (you can undo this afterwards):\n\n");
        foreach (var difference in differences)
        {
            text.Append("• ").Append(difference.OptionTitle).Append(": ").Append(difference.CurrentLabel).Append(" → ").Append(difference.NewLabel).Append('\n');
        }

        if (!await _confirm.ConfirmAsync($"Apply “{profile.Name}”?", text.ToString().TrimEnd(), "Apply profile"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _service.ApplyProfileAsync(profile);
            Report(result, $"Applied “{profile.Name}”.");
            if (result.ChangedAnything)
            {
                _activity.Record(result.Succeeded ? ActivitySeverity.Success : ActivitySeverity.Warning, $"Applied personalization profile {profile.Name}");
            }
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private async Task SaveProfileAsync()
    {
        var name = PersonalizationService.CleanName(string.IsNullOrWhiteSpace(NewProfileName)
            ? $"My look {DateTime.Now.ToString("d", CultureInfo.CurrentCulture)}"
            : NewProfileName);
        if (Profiles.Any(p => !p.IsBuiltIn && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            && !await _confirm.ConfirmAsync("Replace profile?", $"A profile called “{name}” already exists. Replace it with your current look?", "Replace"))
        {
            return;
        }

        try
        {
            await _service.SaveProfileAsync(_service.CaptureCurrent(name));
            NewProfileName = string.Empty;
            Message = $"Saved your current look as “{name}”.";
            _activity.Record(ActivitySeverity.Success, $"Saved personalization profile {name}");
            await LoadProfilesAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Saving profile failed");
            Message = "The profile could not be saved: " + PlainError.Explain(ex);
        }
    }

    private async Task ExportProfileAsync(PersonalizationProfile profile)
    {
        var safe = new string(profile.Name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '-').ToArray());
        var path = _files.PickSaveFile("Export profile", ProfileFilter, safe + ".avgstef-profile.json");
        if (path is null)
        {
            return;
        }

        try
        {
            await _service.ExportAsync(profile, path);
            Message = $"Exported “{profile.Name}” to {path}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "The profile could not be exported: " + PlainError.Explain(ex);
        }
    }

    internal async Task ImportProfileAsync()
    {
        var path = _files.PickFile("Import profile", ProfileFilter);
        if (path is null)
        {
            return;
        }

        var result = await _service.ImportAsync(path);
        if (!result.Succeeded)
        {
            Message = "Import failed: " + result.Error;
            return;
        }

        var profile = result.Profile!;
        var summary = new StringBuilder();
        summary.Append($"“{profile.Name}” contains {Amount.Of(profile.Choices.Count, "known setting")}");
        summary.Append(profile.Wallpaper is null ? "." : " and a wallpaper.");
        summary.Append("\nProfiles only hold avgstef's documented settings, never commands; nothing is applied until you choose to.");
        foreach (var warning in result.Warnings.Take(6))
        {
            summary.Append("\n• ").Append(warning);
        }

        if (!await _confirm.ConfirmAsync("Add imported profile?", summary.ToString(), "Add profile"))
        {
            return;
        }

        try
        {
            await _service.SaveProfileAsync(profile);
            Message = $"Imported “{profile.Name}”. Press Apply on it to review and apply its settings.";
            await LoadProfilesAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "The profile could not be saved: " + PlainError.Explain(ex);
        }
    }

    private async Task DeleteProfileAsync(PersonalizationProfile profile)
    {
        if (!await _confirm.ConfirmAsync("Delete profile?", $"Delete the saved profile “{profile.Name}”? Your current Windows settings are not affected.", "Delete", isDestructive: true))
        {
            return;
        }

        try
        {
            _service.DeleteProfile(profile.Name);
            Message = $"Deleted “{profile.Name}”.";
            await LoadProfilesAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "The profile could not be deleted: " + PlainError.Explain(ex);
        }
    }

    private async Task RestartExplorerAsync()
    {
        if (!await _confirm.ConfirmAsync("Restart Explorer?", "The taskbar and desktop restart, and open File Explorer windows close. Your apps keep running.", "Restart Explorer"))
        {
            return;
        }

        var result = _launcher.RestartExplorer();
        ShowResult(result);
        if (result.Succeeded)
        {
            ExplorerRestartSuggested = false;
        }
    }

    private void Report(PersonalizationResult result, string successText)
    {
        if (result.NeedsExplorerRestart)
        {
            ExplorerRestartSuggested = true;
        }

        if (result.Succeeded && result.ChangedAnything)
        {
            Message = successText;
        }
        else if (result.ChangedAnything)
        {
            Message = $"Some changes were made, but: {string.Join(" ", result.Failed)}";
            _notifications.Post(NotificationSeverity.Warning, "Some personalization changes failed", string.Join("\n", result.Failed));
        }
        else if (result.Failed.Count > 0)
        {
            Message = string.Join(" ", result.Failed);
        }
        else
        {
            Message = "Nothing needed to change.";
        }
    }

    private void ShowResult(Core.Results.OperationResult result) => Message = result.Message;

    private void RefreshCommands()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        ChooseWallpaperCommand.NotifyCanExecuteChanged();
        SaveProfileCommand.NotifyCanExecuteChanged();
        ImportProfileCommand.NotifyCanExecuteChanged();
    }
}
