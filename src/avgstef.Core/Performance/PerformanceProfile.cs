using avgstef.Core.SystemInfo;

namespace avgstef.Core.Performance;

/// <summary>Power and clocks of the graphics card. Zero offsets and 100% are the manufacturer's values.</summary>
public sealed class GraphicsTuning
{
    public const int MinCore = -300;
    public const int MaxCore = 300;
    public const int MinMemory = -1000;
    public const int MaxMemory = 2000;

    /// <summary>Power limit in percent of the card's default.</summary>
    public int Power { get; set; } = 100;

    /// <summary>Core clock offset in MHz.</summary>
    public int Core { get; set; }

    /// <summary>Memory clock offset in MHz, as the driver counts it.</summary>
    public int Memory { get; set; }

    public bool IsDefault => Power == 100 && !IsOverclocked;

    public bool IsOverclocked => Core != 0 || Memory != 0;

    /// <summary>Faster than the manufacturer's clocks, which is what can stop a PC.</summary>
    public bool IsFaster => Core > 0 || Memory > 0;

    public GraphicsTuning Clone() => new() { Power = Power, Core = Core, Memory = Memory };

    public void Normalize()
    {
        Power = Math.Clamp(Power, 30, 150);
        Core = Math.Clamp(Core, MinCore, MaxCore);
        Memory = Math.Clamp(Memory, MinMemory, MaxMemory);
    }

    public bool SameAs(GraphicsTuning? other) => other is not null && other.Power == Power && other.Core == Core && other.Memory == Memory;
}

/// <summary>Everything that decides how fast, how warm and how loud the PC is.</summary>
public sealed class PerformanceProfile
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public FanSetting Fan { get; set; } = new();

    public GraphicsTuning Graphics { get; set; } = new();

    /// <summary>The Windows power mode, or null to leave it alone.</summary>
    public PowerMode? Power { get; set; }

    public bool IsBuiltIn => PerformanceProfiles.BuiltIn.Any(p => string.Equals(p, Id, StringComparison.OrdinalIgnoreCase));

    public PerformanceProfile Clone() => new() { Id = Id, Name = Name, Fan = Fan.Clone(), Graphics = Graphics.Clone(), Power = Power };

    public void Normalize()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "Profile" : Name.Trim()[..Math.Min(Name.Trim().Length, 30)];
        Fan ??= new FanSetting();
        Fan.Normalize();
        Graphics ??= new GraphicsTuning();
        Graphics.Normalize();
        if (Power is { } mode && !Enum.IsDefined(mode))
        {
            Power = null;
        }
    }
}

public static class PerformanceProfiles
{
    public const string Standard = "standard";
    public const string Quiet = "quiet";
    public const string Fast = "fast";
    public const int Most = 12;

    public static IReadOnlyList<string> BuiltIn { get; } = [Standard, Quiet, Fast];

    /// <summary>The built-in profiles never overclock: that is always the user's own, tested choice.</summary>
    public static PerformanceProfile Create(string id) => id switch
    {
        Quiet => new PerformanceProfile
        {
            Id = Quiet,
            Name = "Quiet",
            Fan = new FanSetting { Mode = FanMode.Curve, Curve = [.. FanSetting.Quiet] },
            Graphics = new GraphicsTuning { Power = 80 },
            Power = PowerMode.Efficiency,
        },
        Fast => new PerformanceProfile
        {
            Id = Fast,
            Name = "Fast",
            Fan = new FanSetting { Mode = FanMode.Curve, Curve = [.. FanSetting.Cool] },
            Graphics = new GraphicsTuning { Power = 110 },
            Power = PowerMode.Performance,
        },
        _ => new PerformanceProfile { Id = Standard, Name = "Standard" },
    };
}

/// <summary>A motherboard or graphics card fan with its own rule, by hardware id.</summary>
public sealed class ExtraFan
{
    public FanSetting Setting { get; set; } = new();

    /// <summary>"cpu" or "gpu": the temperature it follows.</summary>
    public string Source { get; set; } = "cpu";

    public string? Name { get; set; }

    public ExtraFan Clone() => new() { Setting = Setting.Clone(), Source = Source, Name = Name };
}

/// <summary>Profiles and choices of the Performance page, saved in performance.json.</summary>
public sealed class PerformanceConfig
{
    public List<PerformanceProfile> Profiles { get; set; } = [.. PerformanceProfiles.BuiltIn.Select(PerformanceProfiles.Create)];

    public string Active { get; set; } = PerformanceProfiles.Standard;

    /// <summary>Use the active profile again when avgstef starts.</summary>
    public bool ApplyAtStart { get; set; } = true;

    /// <summary>Profile to use while a game runs, by game id.</summary>
    public Dictionary<string, string> Games { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Rules for motherboard fans, by hardware id. Fans without a rule stay with the BIOS.</summary>
    public Dictionary<string, ExtraFan> Fans { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set while changed clocks are being tried. Still set at the next start: the PC crashed, so they are not used again.</summary>
    public GraphicsTuning? Trial { get; set; }

    /// <summary>Clocks that were in use when the PC stopped without warning. They wait until the user decides.</summary>
    public GraphicsTuning? Doubted { get; set; }

    /// <summary>The graphics card that <see cref="Proven"/> was tested on.</summary>
    public string? ProvenOn { get; set; }

    /// <summary>The processor settings Windows had before avgstef changed them.</summary>
    public ProcessorTuning? ProcessorBefore { get; set; }

    /// <summary>Clocks that passed the test and were kept. Anything else is tested first.</summary>
    public List<GraphicsTuning> Proven { get; set; } = [];

    public PerformanceProfile? Find(string? id) => Profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public PerformanceProfile Current => Find(Active) ?? Profiles[0];

    /// <summary>True when these clocks were tested, or are no faster in both parts than ones that were.</summary>
    public bool IsProven(GraphicsTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        return (tuning.Core <= 0 && tuning.Memory <= 0) || Proven.Any(p => tuning.Core <= p.Core && tuning.Memory <= p.Memory && tuning.Power <= Math.Max(100, p.Power));
    }

    /// <summary>True when these clocks have to wait: the PC stopped while faster clocks were in use, and nobody has answered yet.</summary>
    public bool IsHeld(GraphicsTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        return Doubted is not null && tuning.IsFaster;
    }

    /// <summary>These clocks, and anything faster, no longer count as tested. Profiles that need them go back to normal clocks.</summary>
    public void Withdraw(GraphicsTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        Doubted = null;
        Proven.RemoveAll(p => p.Core >= tuning.Core && p.Memory >= tuning.Memory);
        foreach (var profile in Profiles.Where(p => p.Graphics.IsOverclocked && !IsProven(p.Graphics)))
        {
            profile.Graphics.Core = profile.Graphics.Memory = 0;
        }
    }

    public PerformanceConfig Clone() => new()
    {
        Profiles = Profiles.Select(p => p.Clone()).ToList(),
        Active = Active,
        ApplyAtStart = ApplyAtStart,
        Games = new Dictionary<string, string>(Games, StringComparer.OrdinalIgnoreCase),
        Fans = Fans.ToDictionary(f => f.Key, f => f.Value.Clone(), StringComparer.OrdinalIgnoreCase),
        Trial = Trial?.Clone(),
        Doubted = Doubted?.Clone(),
        ProvenOn = ProvenOn,
        ProcessorBefore = ProcessorBefore,
        Proven = Proven.Select(p => p.Clone()).ToList(),
    };

    public void Normalize()
    {
        var profiles = new List<PerformanceProfile>();
        foreach (var profile in Profiles ?? [])
        {
            if (profile is null || string.IsNullOrWhiteSpace(profile.Id) || profiles.Any(p => string.Equals(p.Id, profile.Id, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            profile.Normalize();
            profiles.Add(profile);
        }

        for (var i = 0; i < PerformanceProfiles.BuiltIn.Count; i++)
        {
            var id = PerformanceProfiles.BuiltIn[i];
            if (profiles.All(p => !string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                profiles.Insert(Math.Min(i, profiles.Count), PerformanceProfiles.Create(id));
            }
        }

        Profiles = profiles.Take(PerformanceProfiles.Most).ToList();
        if (Find(Active) is null)
        {
            Active = PerformanceProfiles.Standard;
        }

        Games = (Games ?? []).Where(g => Find(g.Value) is not null).ToDictionary(g => g.Key, g => g.Value, StringComparer.OrdinalIgnoreCase);
        Fans = (Fans ?? []).Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var fan in Fans.Values)
        {
            fan.Setting ??= new FanSetting();
            fan.Setting.Normalize();
            fan.Source = fan.Source == "gpu" ? "gpu" : "cpu";
        }

        Trial?.Normalize();
        Doubted?.Normalize();
        Proven = (Proven ?? []).Where(p => p is not null).TakeLast(20).ToList();
        Proven.ForEach(p => p.Normalize());
    }
}
