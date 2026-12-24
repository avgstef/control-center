using System.Globalization;
using avgstef.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace avgstef.App.ViewModels;

/// <summary>Whether a value is fine. Only the last two get a colour.</summary>
public enum ReadingLevel
{
    Normal,
    Attention,
    Problem,
}

/// <summary>One live reading with its graph.</summary>
/// <param name="judge">Says in a word or two whether the value is fine; null for values that are neither good nor bad.</param>
public sealed class LiveReading(string name, double maximum, Func<double, (ReadingLevel Level, string Word)>? judge = null) : ObservableObject
{
    private string _value = "–";
    private string _unit = string.Empty;
    private double _graph = double.NaN;
    private double _share;
    private double _maximum = maximum;
    private ReadingLevel _level;
    private string _judgement = string.Empty;

    public string Name { get; } = name;

    public double Maximum { get => _maximum; set => SetProperty(ref _maximum, value); }

    public string Value { get => _value; private set => SetProperty(ref _value, value); }

    public string Unit { get => _unit; private set => SetProperty(ref _unit, value); }

    public double Graph { get => _graph; private set => SetProperty(ref _graph, value); }

    /// <summary>The reading as 0…1 for the ring.</summary>
    public double Share { get => _share; private set => SetProperty(ref _share, value); }

    public ReadingLevel Level { get => _level; private set => SetProperty(ref _level, value); }

    /// <summary>Follows the name, for example ", cool", or is empty.</summary>
    public string Judgement { get => _judgement; private set => SetProperty(ref _judgement, value); }

    /// <summary>Graphics chips slow themselves down from about 83 to 90 °C; below 70 there is a lot of room.</summary>
    public static (ReadingLevel Level, string Word) JudgeGraphicsHeat(double degrees) => degrees switch
    {
        < 65 => (ReadingLevel.Normal, "cool"),
        < 82 => (ReadingLevel.Normal, "fine under load"),
        < 90 => (ReadingLevel.Attention, "hot"),
        _ => (ReadingLevel.Problem, "too hot"),
    };

    public static (ReadingLevel Level, string Word) JudgeMemory(double percent) => percent switch
    {
        < 85 => (ReadingLevel.Normal, string.Empty),
        < 95 => (ReadingLevel.Attention, "getting full"),
        _ => (ReadingLevel.Problem, "full"),
    };

    public void Set(double? value, string unit, double? graph = null, string format = "0")
    {
        Value = value?.ToString(format, CultureInfo.CurrentCulture) ?? "–";
        Unit = value is null ? "not reported" : unit;
        Graph = graph ?? value ?? double.NaN;
        var (level, word) = judge is not null && !double.IsNaN(Graph) ? judge(Graph) : (ReadingLevel.Normal, string.Empty);
        Level = level;
        Judgement = word.Length == 0 ? string.Empty : ", " + word;
        Share = double.IsNaN(Graph) || Maximum <= 0 ? 0 : Math.Clamp(Graph / Maximum, 0, 1);
    }
}
