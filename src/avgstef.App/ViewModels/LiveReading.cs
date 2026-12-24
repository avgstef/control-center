using System.Globalization;
using avgstef.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace avgstef.App.ViewModels;

/// <summary>One live reading with its graph.</summary>
public sealed class LiveReading(string name, double maximum) : ObservableObject
{
    private string _value = "–";
    private string _unit = string.Empty;
    private double _graph = double.NaN;
    private double _share;
    private double _maximum = maximum;

    public string Name { get; } = name;

    public double Maximum { get => _maximum; set => SetProperty(ref _maximum, value); }

    public string Value { get => _value; private set => SetProperty(ref _value, value); }

    public string Unit { get => _unit; private set => SetProperty(ref _unit, value); }

    public double Graph { get => _graph; private set => SetProperty(ref _graph, value); }

    /// <summary>The reading as 0…1 for the ring.</summary>
    public double Share { get => _share; private set => SetProperty(ref _share, value); }

    public void Set(double? value, string unit, double? graph = null, string format = "0")
    {
        Value = value?.ToString(format, CultureInfo.CurrentCulture) ?? "–";
        Unit = value is null ? "not reported" : unit;
        Graph = graph ?? value ?? double.NaN;
        Share = double.IsNaN(Graph) || Maximum <= 0 ? 0 : Math.Clamp(Graph / Maximum, 0, 1);
    }
}
