using System.Globalization;
using System.Text.RegularExpressions;
using avgstef.Core.Modules;
using CommunityToolkit.Mvvm.ComponentModel;

namespace avgstef.App.ViewModels;

/// <summary>
/// A live figure shown as a graphic tile in a page hero. Pages update <see cref="Value"/> as their data changes.
/// Values that read as a share ("42%", "3 / 8") also draw a ring gauge.
/// </summary>
public sealed class HeroStat : ObservableObject
{
    private string _value;
    private double? _progress;
    private string? _hint;

    public HeroStat(string label, string value, string iconKey)
    {
        Label = label ?? throw new ArgumentNullException(nameof(label));
        _value = value ?? string.Empty;
        _progress = ParseProgress(_value);
        IconKey = iconKey ?? throw new ArgumentNullException(nameof(iconKey));
    }

    public string Label { get; }

    /// <summary>Text for a stat value; blank becomes a dash so pills never collapse.</summary>
    public static string Show(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    public string IconKey { get; }

    public string Value
    {
        get => _value;
        set
        {
            if (SetProperty(ref _value, value ?? string.Empty))
            {
                Progress = ParseProgress(_value);
                OnPropertyChanged(nameof(ToolTip));
            }
        }
    }

    /// <summary>0…1 when the value is a percentage or a fraction; null otherwise (no ring is drawn).</summary>
    public double? Progress
    {
        get => _progress;
        private set
        {
            if (SetProperty(ref _progress, value))
            {
                OnPropertyChanged(nameof(HasProgress));
                OnPropertyChanged(nameof(ProgressValue));
            }
        }
    }

    public bool HasProgress => ShowRing && _progress.HasValue;

    /// <summary>False for percentages that are settings rather than shares (such as an interface scale of 125%).</summary>
    public bool ShowRing { get; init; } = true;

    public double ProgressValue => _progress ?? 0;

    /// <summary>A one-line explanation of what the figure means, shown in the tile's tooltip.</summary>
    public string? Hint
    {
        get => _hint;
        set
        {
            if (SetProperty(ref _hint, value))
            {
                OnPropertyChanged(nameof(ToolTip));
            }
        }
    }

    public string ToolTip => string.IsNullOrWhiteSpace(_hint) ? $"{Label}: {Show(_value)}" : $"{Label}: {Show(_value)}\n{_hint}";

    /// <summary>Reads "42%", "42.5 %" or "3 / 8" (also "3 of 8") as a share between 0 and 1.</summary>
    public static double? ParseProgress(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var percent = PercentPattern.Match(value);
        if (percent.Success && double.TryParse(percent.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
        {
            return Math.Clamp(p / 100, 0, 1);
        }

        var fraction = FractionPattern.Match(value);
        if (fraction.Success
            && double.TryParse(fraction.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var part)
            && double.TryParse(fraction.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole)
            && whole > 0)
        {
            return Math.Clamp(part / whole, 0, 1);
        }

        return null;
    }

    private static readonly Regex PercentPattern = new(@"(\d+(?:[.,]\d+)?)\s*%", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static readonly Regex FractionPattern = new(@"^\s*(\d+)\s*(?:/|of)\s*(\d+)\s*$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
}

/// <summary>Implemented by page view models that show live stats in the shared hero.</summary>
public interface IHasHeroStats
{
    IReadOnlyList<HeroStat> HeroStats { get; }
}

/// <summary>A linked bubble in the hero that opens a related module.</summary>
public sealed record RelatedModule(string Id, string Title, string IconKey, bool IsAvailable)
{
    public string ToolTip => IsAvailable ? $"Open {Title}" : $"{Title} · planned";
}

/// <summary>The hero shown at the top of every module page except the home hub.</summary>
public sealed class PageHeroViewModel
{
    public PageHeroViewModel(ModuleDescriptor module, IReadOnlyList<RelatedModule> related, IReadOnlyList<HeroStat> stats, string greeting)
    {
        Module = module ?? throw new ArgumentNullException(nameof(module));
        Related = related ?? [];
        Stats = stats ?? [];
        Greeting = greeting ?? string.Empty;
    }

    public ModuleDescriptor Module { get; }

    public string Title => Module.Title;

    public string Summary => Module.Summary;

    public string IconKey => Module.IconKey;

    public string Overline => Module.IsAvailable ? Greeting : $"Planned · Phase {Module.RoadmapPhase}";

    public string Greeting { get; }

    public IReadOnlyList<RelatedModule> Related { get; }

    public IReadOnlyList<HeroStat> Stats { get; }

    public bool HasStats => Stats.Count > 0;
}
