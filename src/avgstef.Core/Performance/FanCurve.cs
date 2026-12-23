namespace avgstef.Core.Performance;

public enum FanMode
{
    /// <summary>The manufacturer's own control.</summary>
    Automatic,

    /// <summary>Follows a curve: temperature in, fan speed out.</summary>
    Curve,

    /// <summary>One speed, whatever the temperature. The safety limit still applies.</summary>
    Fixed,
}

/// <summary>One point of a fan curve.</summary>
public sealed record FanPoint(double Temperature, double Speed);

/// <summary>How one fan is controlled.</summary>
public sealed class FanSetting
{
    public const int Points = 6;
    public const double MinTemperature = 20;
    public const double MaxTemperature = 100;

    public FanMode Mode { get; set; }

    public double FixedSpeed { get; set; } = 60;

    public List<FanPoint> Curve { get; set; } = [.. Balanced];

    public static IReadOnlyList<FanPoint> Quiet { get; } = [new(30, 0), new(48, 0), new(58, 32), new(68, 45), new(78, 65), new(88, 100)];

    public static IReadOnlyList<FanPoint> Balanced { get; } = [new(30, 25), new(45, 32), new(56, 45), new(66, 60), new(76, 78), new(85, 100)];

    public static IReadOnlyList<FanPoint> Cool { get; } = [new(30, 38), new(42, 48), new(52, 62), new(61, 76), new(70, 90), new(78, 100)];

    public FanSetting Clone() => new() { Mode = Mode, FixedSpeed = FixedSpeed, Curve = [.. Curve] };

    /// <summary>Repairs damaged values: six points, rising temperatures, speeds that never fall while it gets hotter.</summary>
    public void Normalize()
    {
        if (!Enum.IsDefined(Mode))
        {
            Mode = FanMode.Automatic;
        }

        FixedSpeed = double.IsFinite(FixedSpeed) ? Math.Clamp(FixedSpeed, 0, 100) : 60;
        var points = (Curve ?? []).Where(p => p is not null && double.IsFinite(p.Temperature) && double.IsFinite(p.Speed)).OrderBy(p => p.Temperature).ToList();
        if (points.Count != Points)
        {
            Curve = [.. Balanced];
            return;
        }

        var temperature = MinTemperature - 1;
        var speed = 0.0;
        for (var i = 0; i < Points; i++)
        {
            temperature = Math.Clamp(Math.Max(points[i].Temperature, temperature + 1), MinTemperature, MaxTemperature - (Points - 1 - i));
            speed = Math.Clamp(Math.Max(points[i].Speed, speed), 0, 100);
            points[i] = new FanPoint(Math.Round(temperature, 1), Math.Round(speed, 1));
        }

        Curve = points;
    }

    /// <summary>Moves one point and pushes its neighbours along, so the curve stays valid while it is dragged.</summary>
    public void Move(int index, double temperature, double speed)
    {
        if (index < 0 || index >= Curve.Count)
        {
            return;
        }

        temperature = Math.Clamp(temperature, MinTemperature + index, MaxTemperature - (Curve.Count - 1 - index));
        speed = Math.Clamp(speed, 0, 100);
        Curve[index] = new FanPoint(Math.Round(temperature), Math.Round(speed));
        for (var i = index + 1; i < Curve.Count; i++)
        {
            Curve[i] = new FanPoint(Math.Max(Curve[i].Temperature, Curve[i - 1].Temperature + 1), Math.Max(Curve[i].Speed, Curve[i - 1].Speed));
        }

        for (var i = index - 1; i >= 0; i--)
        {
            Curve[i] = new FanPoint(Math.Min(Curve[i].Temperature, Curve[i + 1].Temperature - 1), Math.Min(Curve[i].Speed, Curve[i + 1].Speed));
        }
    }

    public static double Evaluate(IReadOnlyList<FanPoint> curve, double temperature)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (curve.Count == 0)
        {
            return 100;
        }

        if (temperature <= curve[0].Temperature)
        {
            return curve[0].Speed;
        }

        for (var i = 1; i < curve.Count; i++)
        {
            if (temperature <= curve[i].Temperature)
            {
                var (from, to) = (curve[i - 1], curve[i]);
                return from.Speed + ((to.Speed - from.Speed) * (temperature - from.Temperature) / Math.Max(0.1, to.Temperature - from.Temperature));
            }
        }

        return curve[^1].Speed;
    }
}

/// <summary>
/// Decides the speed of one fan, second by second. It speeds up at once, slows down gently, ignores small temperature
/// changes, and takes no risks: without a temperature the manufacturer's control takes over, and at the safety limit
/// the fan runs at full speed.
/// </summary>
public sealed class FanGovernor(double safetyLimit = FanGovernor.DefaultLimit)
{
    public const double DefaultLimit = 87;

    /// <summary>Below this many percent most fans stall, so anything between is raised to it. 0 means stopped.</summary>
    public const double LowestTurning = 20;

    private const double Hysteresis = 3;
    private const double SlowDownPerSecond = 4;
    private const int MissedReadings = 3;

    private double? _held;
    private double? _speed;
    private int _missed;

    /// <returns>The speed in percent, or null for the manufacturer's own control.</returns>
    public double? Next(FanSetting setting, double? temperature, double seconds, double lowest = 0)
    {
        ArgumentNullException.ThrowIfNull(setting);
        if (setting.Mode == FanMode.Automatic)
        {
            Reset();
            return null;
        }

        if (temperature is not { } now || !double.IsFinite(now))
        {
            // One failed reading is no reason to change anything; several are.
            return ++_missed < MissedReadings ? _speed : null;
        }

        _missed = 0;
        if (now >= safetyLimit)
        {
            _held = now;
            return _speed = 100;
        }

        if (_held is not { } held || now > held || now < held - Hysteresis)
        {
            _held = now;
        }

        var wanted = setting.Mode == FanMode.Fixed ? setting.FixedSpeed : FanSetting.Evaluate(setting.Curve, _held.Value);
        if (_speed is { } last && wanted < last)
        {
            wanted = Math.Max(wanted, last - (SlowDownPerSecond * seconds));
        }

        if (wanted > 0)
        {
            wanted = Math.Max(wanted, wanted < LowestTurning / 2 ? 0 : LowestTurning);
        }

        return _speed = Math.Clamp(Math.Max(wanted, lowest), 0, 100);
    }

    public void Reset()
    {
        _held = null;
        _speed = null;
        _missed = 0;
    }
}
