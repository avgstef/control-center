using System.Globalization;
using avgstef.App.Demo;
using avgstef.App.Services;
using avgstef.Core.Crashes;
using avgstef.Core.Formatting;
using avgstef.Core.Modules;
using avgstef.Core.Results;
using avgstef.Modules.Crashes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace avgstef.App.ViewModels;

/// <summary>One crash as the page shows it: what Windows wrote down, what is likely, and what to do.</summary>
public sealed class CrashItem(ExplainedCrash crash)
{
    public string Title => crash.Game is { } game && crash.Crash.Kind == CrashKind.Program ? $"{game} crashed" : crash.Game is { } name && crash.Crash.Kind == CrashKind.Hang ? $"{name} stopped answering" : crash.Crash.Title;

    public string When => crash.Crash.At.ToLocalTime().ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture) + (crash.Crash.Count > 1 ? $", {crash.Crash.Count.ToString(CultureInfo.CurrentCulture)} times that day" : string.Empty);

    public string IconKey => crash.Crash.Kind switch
    {
        CrashKind.GraphicsReset => "Icon.Gpu",
        CrashKind.Hardware => "Icon.Cpu",
        CrashKind.Program or CrashKind.Hang => crash.Game is null ? "Icon.Package" : "Icon.Gamepad",
        _ => "Icon.Monitor",
    };

    /// <summary>Facts from the Windows log.</summary>
    public string Recorded => string.Join(" ", crash.Crash.Recorded);

    public IReadOnlyList<string> Around => crash.Around;

    public bool HasAround => crash.Around.Count > 0;

    /// <summary>A likelihood, said as one. "Unknown" is an answer too.</summary>
    public string Likely => crash.Crash.Suspects.Count == 0
        ? "Unknown. What Windows wrote down does not point anywhere."
        : $"Often {CrashBook.Name(crash.Crash.Suspects[0])}{(crash.Crash.Suspects.Count > 1 ? $", less often {string.Join(" or ", crash.Crash.Suspects.Skip(1).Select(CrashBook.Name))}" : string.Empty)}. This is experience with such crashes, not a finding on this PC.";

    public IReadOnlyList<string> Steps => crash.Crash.Suspects.Count > 0 ? crash.Crash.Suspects.Select(CrashBook.Step).ToList()
        : crash.Game is not null ? [CrashBook.Step(Suspect.GameFiles), "If it happens again in the same place, look at the game’s own forum: others will have it too."]
        : [];

    public bool HasSteps => Steps.Count > 0;
}

/// <summary>Care, Crashes: what Windows recorded in the last 30 days, in plain words.</summary>
public sealed class CrashesViewModel : ObservableObject, IPageLifecycle
{
    private readonly CrashService _crashes;
    private readonly GameBoostService _games;
    private readonly INavigationService _navigation;
    private readonly ILogger<CrashesViewModel> _logger;
    private IReadOnlyList<ExplainedCrash> _all = [];
    private bool _showPrograms;
    private bool _isLoading;
    private bool _isLoaded;
    private string? _message;

    public CrashesViewModel(CrashService crashes, GameBoostService games, INavigationService navigation, ILogger<CrashesViewModel> logger)
    {
        _crashes = crashes ?? throw new ArgumentNullException(nameof(crashes));
        _games = games ?? throw new ArgumentNullException(nameof(games));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        RefreshCommand = new AsyncRelayCommand(LoadAsync, () => !_isLoading);
        ChangesCommand = new RelayCommand(() => _navigation.NavigateTo(ModuleIds.Changes));
    }

    public IReadOnlyList<CrashItem> Items { get; private set; } = [];

    public IAsyncRelayCommand RefreshCommand { get; }

    public IRelayCommand ChangesCommand { get; }

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public string Headline => _isLoading && !_isLoaded ? "Reading the Windows log"
        : !_isLoaded ? "The Windows log could not be read"
        : _all.Count(c => c.IsImportant) is var count && count == 0 ? $"No crashes of the PC or a game in the last {CrashService.Days} days"
        : $"{Amount.Of(count, "crash", "crashes")} in the last {CrashService.Days} days";

    public int OtherPrograms => _all.Count(c => !c.IsImportant);

    public bool HasOtherPrograms => OtherPrograms > 0;

    public string OtherText => $"Also show {Amount.Of(OtherPrograms, "crash", "crashes")} of other programs";

    public bool ShowPrograms
    {
        get => _showPrograms;
        set
        {
            if (SetProperty(ref _showPrograms, value))
            {
                Show();
            }
        }
    }

    public void OnNavigatedTo() => _ = LoadAsync();

    public void OnNavigatedFrom()
    {
    }

    internal async Task LoadAsync()
    {
        if (_isLoading)
        {
            return;
        }

        _isLoading = true;
        RefreshCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(Headline));
        Message = null;
        try
        {
            _all = DemoMode.IsOn ? DemoCrashes.All(DateTimeOffset.Now) : await _crashes.ReadAsync(_games.Games);
            _isLoaded = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "Crashes could not be read");
            Message = PlainError.Explain(ex);
        }
        finally
        {
            _isLoading = false;
            RefreshCommand.NotifyCanExecuteChanged();
        }

        Show();
    }

    private void Show()
    {
        Items = _all.Where(c => c.IsImportant || _showPrograms).Take(100).Select(c => new CrashItem(c)).ToList();
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(Headline));
        OnPropertyChanged(nameof(HasOtherPrograms));
        OnPropertyChanged(nameof(OtherText));
    }
}
