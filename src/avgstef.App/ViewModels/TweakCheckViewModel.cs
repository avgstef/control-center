using System.Globalization;
using System.IO;
using avgstef.App.Services;
using avgstef.Core.Formatting;
using avgstef.Core.Modules;
using avgstef.Core.Optimization;
using avgstef.Core.Results;
using avgstef.Modules.Optimization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>One line of the checked text.</summary>
public sealed class CheckedLine(TranslatedLine line, bool isActive)
{
    public string Number => line.Line.Number.ToString(CultureInfo.CurrentCulture);

    public string Source => line.Line.Text;

    public TextVerdict Verdict => line.Verdict;

    public bool IsActive => isActive;

    public string VerdictText => isActive ? "Already on" : line.Verdict switch
    {
        TextVerdict.Offered => "In avgstef",
        TextVerdict.Taste => "Not about speed",
        TextVerdict.Default => "Changes nothing",
        TextVerdict.Placebo => "Does nothing",
        TextVerdict.Harmful => "Harmful",
        _ => "Unknown",
    };

    public string Text => line.Tweak is { } tweak ? $"{tweak.Name}. {line.Text}" : line.Text;

    /// <summary>Harmful and unknown lines are the ones to read, so they are marked.</summary>
    public string Level => line.Verdict switch { TextVerdict.Harmful => "Bad", TextVerdict.Unknown => "Open", TextVerdict.Offered => "Good", _ => "Plain" };

    internal TweakDefinition? Tweak => line.Tweak;
}

/// <summary>
/// Tune, Check a tweak: reads a registry file, a script or pasted text and says what each line does. The text is never run;
/// what avgstef has itself can be opened in the list of tweaks, with review and undo.
/// </summary>
public sealed class TweakCheckViewModel : ObservableObject
{
    private readonly TweakEngine _engine;
    private readonly OptimizationViewModel _tweaks;
    private readonly INavigationService _navigation;
    private readonly IFileDialogService _files;
    private string _text = string.Empty;
    private string? _source;
    private string? _message;
    private bool _isChecked;

    public TweakCheckViewModel(TweakEngine engine, OptimizationViewModel tweaks, INavigationService navigation, IFileDialogService files)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _tweaks = tweaks ?? throw new ArgumentNullException(nameof(tweaks));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => _text.Trim().Length > 0);
        OpenFileCommand = new AsyncRelayCommand(OpenFileAsync);
        ClearCommand = new RelayCommand(() => { Text = string.Empty; _source = null; Forget(); }, () => _text.Length > 0 || _isChecked);
        PickCommand = new AsyncRelayCommand(PickAsync, () => Offered.Count > 0);
        ExampleCommand = new AsyncRelayCommand(async () => { Text = Example; _source = null; await CheckAsync(); });
    }

    private const string Example = """
        reg add "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile" /v NetworkThrottlingIndex /t REG_DWORD /d 0xffffffff /f
        bcdedit /set useplatformclock true
        reg add "HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management" /v SecondLevelDataCache /t REG_DWORD /d 1024 /f
        sc config WinDefend start= disabled
        reg add "HKCU\Software\GamerBoost" /v FpsUnlock /t REG_DWORD /d 1 /f
        """;

    public string Text
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value ?? string.Empty))
            {
                Forget();
            }
        }
    }

    public IReadOnlyList<CheckedLine> Lines { get; private set; } = [];

    public bool HasLines => Lines.Count > 0;

    public string Summary { get; private set; } = string.Empty;

    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public IAsyncRelayCommand CheckCommand { get; }

    public IAsyncRelayCommand OpenFileCommand { get; }

    public IRelayCommand ClearCommand { get; }

    /// <summary>Opens the list of tweaks with the ones from the text chosen. Nothing is applied yet.</summary>
    public IAsyncRelayCommand PickCommand { get; }

    public IAsyncRelayCommand ExampleCommand { get; }

    public string PickText => $"Choose {Amount.Of(Offered.Count, "tweak")} in Tune";

    public bool CanPick => Offered.Count > 0;

    private IReadOnlyList<string> Offered { get; set; } = [];

    /// <summary>Reads a file dropped on the page or chosen in the dialog.</summary>
    public async Task ReadFileAsync(string path)
    {
        try
        {
            if (new FileInfo(path).Length > TweakText.MostCharacters * 2)
            {
                Message = "This file is too large for a list of tweaks.";
                return;
            }

            // Registry files are saved as UTF-16 by Windows; the reader recognises that by the first bytes.
            using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
            var text = await reader.ReadToEndAsync();
            if (text.Contains('\0', StringComparison.Ordinal))
            {
                Message = "This is a program, not a text. avgstef cannot say what it does.";
                return;
            }

            Text = text;
            _source = Path.GetFileName(path);
            await CheckAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Message = "The file could not be read: " + PlainError.Explain(ex);
        }
    }

    internal async Task CheckAsync()
    {
        Message = null;
        IReadOnlyList<TranslatedLine> lines;
        try
        {
            var text = _text;
            lines = await Task.Run(() => TweakTranslator.Translate(text));
        }
        catch (ArgumentException ex)
        {
            Message = ex.Message;
            return;
        }

        var tweaks = lines.Select(l => l.Tweak).OfType<TweakDefinition>().DistinctBy(t => t.Id).ToList();
        var on = (await _engine.GetStatusAsync(tweaks)).Where(s => s.State == TweakState.Applied).Select(s => s.Tweak.Id).ToHashSet(StringComparer.Ordinal);
        Lines = lines.Where(l => l.Verdict != TextVerdict.Nothing).Select(l => new CheckedLine(l, l.Tweak is { } t && on.Contains(t.Id))).ToList();
        Offered = tweaks.Select(t => t.Id).Where(id => !on.Contains(id)).ToList();
        Summary = (_source is { } name ? name + ": " : string.Empty) + TweakTranslator.Summary(lines);
        _isChecked = true;
        Show();
    }

    private async Task OpenFileAsync()
    {
        if (_files.PickFile("Open a registry file or script to check", "Registry files and scripts|*.reg;*.bat;*.cmd;*.ps1;*.txt|All files|*.*") is { } path)
        {
            await ReadFileAsync(path);
        }
    }

    private async Task PickAsync()
    {
        var ids = Offered;
        _navigation.NavigateTo(ModuleIds.Optimization);
        await _tweaks.PickAsync(ids);
    }

    private void Forget()
    {
        Lines = [];
        Offered = [];
        Summary = string.Empty;
        _isChecked = false;
        Message = null;
        Show();
    }

    private void Show()
    {
        OnPropertyChanged(nameof(Lines));
        OnPropertyChanged(nameof(HasLines));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(PickText));
        OnPropertyChanged(nameof(CanPick));
        CheckCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
        PickCommand.NotifyCanExecuteChanged();
    }
}
