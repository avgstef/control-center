using avgstef.Core.Performance;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Performance;

/// <summary>
/// The main graphics card. NVIDIA cards are read and set through NVIDIA's own library; fans that it does not offer, and
/// the fans of AMD and Intel cards, go through LibreHardwareMonitor. Neither needs an extra driver.
/// </summary>
public sealed class WindowsGraphicsCard : IGraphicsCard, IDisposable
{
    private const ulong PowerCap = 0x4 | 0x80;
    private const ulong Heat = 0x20 | 0x40;
    private const string FansThroughNvml = "nvmlDeviceSetFanSpeed_v2";

    private readonly ILogger<WindowsGraphicsCard> _logger;
    private readonly object _gate = new();
    private readonly HashSet<uint> _ownFans = [];
    private Nvml? _nvml;
    private Computer? _computer;
    private IHardware? _card;
    private List<IControl> _controls = [];
    private GraphicsLimits? _limits;
    private bool _opened;
    private bool _nvmlFans;
    private bool _ownPower;
    private bool _ownClocks;
    private bool _disposed;

    public WindowsGraphicsCard(ILogger<WindowsGraphicsCard> logger) => _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public GraphicsLimits? Limits
    {
        get
        {
            lock (_gate)
            {
                Open();
                return _limits;
            }
        }
    }

    public GraphicsLink? ReadLink()
    {
        lock (_gate)
        {
            Open();
            return _nvml is { } card
                ? new GraphicsLink(card.Name, card.ReadMemory()?.Total, card.ReadWindow(), (int?)card.Get("nvmlDeviceGetCurrPcieLinkWidth"), (int?)card.Get("nvmlDeviceGetMaxPcieLinkWidth"))
                : null;
        }
    }

    public GraphicsReading Read()
    {
        lock (_gate)
        {
            Open();
            if (_nvml is { } card)
            {
                const double gigabyte = 1024d * 1024 * 1024;
                var memory = card.ReadMemory();
                var reasons = card.GetFlags("nvmlDeviceGetCurrentClocksThrottleReasons") ?? 0;
                return new GraphicsReading(
                    card.Get("nvmlDeviceGetTemperature", 0u),
                    card.GetPair("nvmlDeviceGetUtilizationRates")?.First,
                    FanSpeed(card),
                    card.Get("nvmlDeviceGetPowerUsage") / 1000d,
                    card.Get("nvmlDeviceGetClockInfo", 0u),
                    card.Get("nvmlDeviceGetClockInfo", 2u),
                    memory?.Used / gigabyte,
                    memory?.Total / gigabyte,
                    (reasons & Heat) != 0 ? "Temperature" : (reasons & PowerCap) != 0 ? "Power limit" : null);
            }

            if (_card is null)
            {
                return GraphicsReading.Empty;
            }

            _card.Update();
            return new GraphicsReading(
                Sensor(SensorType.Temperature, "GPU Core"),
                Sensor(SensorType.Load, "GPU Core"),
                Sensor(SensorType.Control, "GPU Fan"),
                Sensor(SensorType.Power, "GPU Package"),
                Sensor(SensorType.Clock, "GPU Core"),
                Sensor(SensorType.Clock, "GPU Memory"),
                Sensor(SensorType.SmallData, "GPU Memory Used") / 1024,
                Sensor(SensorType.SmallData, "GPU Memory Total") / 1024,
                null);
        }
    }

    public string? SetFan(double? speed)
    {
        lock (_gate)
        {
            Open();
            if (_disposed || _limits is not { CanSetFan: true })
            {
                return "The fan of this graphics card cannot be controlled.";
            }

            if (_nvmlFans && _nvml is { } card)
            {
                string? error = null;
                var fans = Math.Clamp(card.Get("nvmlDeviceGetNumFans") ?? 1, 1, 8);
                for (uint fan = 0; fan < fans; fan++)
                {
                    if (speed is null && !_ownFans.Contains(fan))
                    {
                        continue;
                    }

                    var code = speed is { } percent ? card.Set(FansThroughNvml, fan, (uint)Math.Round(percent)) : card.Set("nvmlDeviceSetDefaultFanSpeed_v2", fan);
                    if (code != Nvml.Success)
                    {
                        error = Nvml.Explain(code);
                    }
                    else if (speed is null)
                    {
                        _ownFans.Remove(fan);
                    }
                    else
                    {
                        _ownFans.Add(fan);
                    }
                }

                if (error is null || _controls.Count == 0 || error == Nvml.Explain(Nvml.NoPermission))
                {
                    return error;
                }

                // Some drivers list the function but do not support it for this card.
                _nvmlFans = false;
            }

            foreach (var control in _controls)
            {
                if (speed is { } percent)
                {
                    control.SetSoftware((float)Math.Clamp(percent, control.MinSoftwareValue, control.MaxSoftwareValue));
                }
                else if (control.ControlMode == ControlMode.Software)
                {
                    control.SetDefault();
                }
            }

            return null;
        }
    }

    public string? Apply(GraphicsTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        lock (_gate)
        {
            Open();
            if (_disposed || _nvml is not { } card || _limits is not { } limits)
            {
                return tuning.IsDefault ? null : "Power and clocks can only be changed on NVIDIA cards.";
            }

            if (limits.CanSetPower && (tuning.Power != 100 || _ownPower))
            {
                var watts = limits.DefaultWatts * Math.Clamp(tuning.Power, limits.MinPower, limits.MaxPower) / 100;
                var code = card.Set("nvmlDeviceSetPowerManagementLimit", (uint)Math.Round(watts * 1000));
                if (code != Nvml.Success)
                {
                    return "Power limit: " + Nvml.Explain(code);
                }

                _ownPower = tuning.Power != 100;
            }

            if (limits.CanSetClocks && (tuning.IsOverclocked || _ownClocks))
            {
                var core = Math.Clamp(tuning.Core, limits.MinCore, limits.MaxCore);
                var memory = Math.Clamp(tuning.Memory, limits.MinMemory, limits.MaxMemory);
                _ownClocks = true;
                var code = SetClock(card, "nvmlDeviceSetGpcClkVfOffset", 0, core);
                if (code == Nvml.Success)
                {
                    code = SetClock(card, "nvmlDeviceSetMemClkVfOffset", 2, memory);
                }

                if (code != Nvml.Success)
                {
                    SetClock(card, "nvmlDeviceSetGpcClkVfOffset", 0, 0);
                    return "Clocks: " + Nvml.Explain(code);
                }

                _ownClocks = tuning.IsOverclocked;
            }

            return null;
        }
    }

    public string? Reset()
    {
        lock (_gate)
        {
            if (!_opened || _disposed)
            {
                return null;
            }

            var error = Apply(new GraphicsTuning());
            if (_limits is { CanSetFan: true })
            {
                error = SetFan(null) ?? error;
            }

            if (error is not null)
            {
                _logger.LogWarning("The graphics card could not be put back: {Error}", error);
            }

            return error;
        }
    }

    /// <summary>Puts everything back even though another process changed it: after a crash, or for the watchdog.</summary>
    public string? ForceReset()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }

            Open();
            if (_limits is not { } limits)
            {
                return null;
            }

            _ownPower = _ownClocks = true;
            for (uint fan = 0; fan < 8; fan++)
            {
                _ownFans.Add(fan);
            }

            foreach (var control in _controls)
            {
                control.SetDefault();
            }

            var error = Apply(new GraphicsTuning());
            if (limits.CanSetFan)
            {
                error = SetFan(null) ?? error;
            }

            if (error is not null)
            {
                _logger.LogWarning("The graphics card could not be put back: {Error}", error);
            }

            return error;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            Reset();
            _disposed = true;
            _computer?.Close();
            _nvml?.Dispose();
            _nvml = null;
            _card = null;
        }
    }

    private static int SetClock(Nvml card, string name, uint kind, int megahertz)
    {
        var code = card.SetSignedValue(name, megahertz);
        return code == Nvml.Success ? code : card.SetOffset(kind, megahertz) is var other && other == Nvml.Success ? other : code;
    }

    private static double? FanSpeed(Nvml card)
    {
        double? fastest = null;
        var fans = card.Get("nvmlDeviceGetNumFans") ?? 1;
        for (uint fan = 0; fan < Math.Min(fans, 8); fan++)
        {
            if (card.Get("nvmlDeviceGetFanSpeed_v2", fan) is { } speed)
            {
                fastest = Math.Max(fastest ?? 0, speed);
            }
        }

        return fastest ?? card.Get("nvmlDeviceGetFanSpeed");
    }

    private double? Sensor(SensorType type, string name)
        => _card?.Sensors.Where(s => s.SensorType == type).OrderByDescending(s => s.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).FirstOrDefault()?.Value;

    private void Open()
    {
        if (_opened)
        {
            return;
        }

        _opened = true;
        try
        {
            _nvml = Nvml.Open(_logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "The NVIDIA library could not be opened");
        }

        _nvmlFans = _nvml?.Has(FansThroughNvml) == true && _nvml.Has("nvmlDeviceSetDefaultFanSpeed_v2") && FanSpeed(_nvml) is not null;
        if (!_nvmlFans)
        {
            OpenLibrary();
        }

        if (_nvml is { } card)
        {
            var standard = card.Get("nvmlDeviceGetPowerManagementDefaultLimit") / 1000d ?? 0;
            var range = card.GetPair("nvmlDeviceGetPowerManagementLimitConstraints");
            var canPower = standard > 0 && range is { } r && r.Second > r.First;
            var core = card.GetRange("nvmlDeviceGetGpcClkMinMaxVfOffset") ?? (card.GetOffset(0) is { } c ? (c.Lowest, c.Highest) : null);
            var memory = card.GetRange("nvmlDeviceGetMemClkMinMaxVfOffset") ?? (card.GetOffset(2) is { } m ? (m.Lowest, m.Highest) : null);
            var fans = card.GetPair("nvmlDeviceGetMinMaxFanSpeed");
            _limits = new GraphicsLimits(
                card.Name,
                _nvmlFans || _controls.Count > 0,
                fans?.First ?? 30,
                canPower,
                canPower ? (int)Math.Ceiling(range!.Value.First / 10d / standard) : 100,
                canPower ? (int)Math.Floor(range!.Value.Second / 10d / standard) : 100,
                standard,
                core is { Highest: > 0 },
                Math.Max(GraphicsTuning.MinCore, core?.Lowest ?? 0),
                Math.Min(GraphicsTuning.MaxCore, core?.Highest ?? 0),
                Math.Max(GraphicsTuning.MinMemory, memory?.Lowest ?? 0),
                Math.Min(GraphicsTuning.MaxMemory, memory?.Highest ?? 0));
        }
        else if (_card is not null)
        {
            _limits = new GraphicsLimits(_card.Name, _controls.Count > 0, 0, false, 100, 100, 0, false, 0, 0, 0, 0);
        }

        _logger.LogInformation("Graphics card control: {Limits}", _limits);
    }

    private void OpenLibrary()
    {
        try
        {
            _computer = new Computer { IsGpuEnabled = true };
            _computer.Open();
            _card = _computer.Hardware
                .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
                .OrderBy(h => h.HardwareType == HardwareType.GpuIntel)
                .FirstOrDefault();
            _card?.Update();
            _controls = _card?.Sensors.Select(s => s.Control).OfType<IControl>().ToList() ?? [];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "The graphics card's fans could not be opened");
        }
    }
}
