using System.Globalization;

namespace avgstef.Core.Gaming;

/// <summary>Where a game was found.</summary>
public enum GameLauncher
{
    Steam,
    Epic,
    Gog,
    Xbox,
    BattleNet,
    EA,
    Ubisoft,
    Riot,
    Roblox,
    Custom,
}

/// <summary>An installed game found in a launcher's own files, or added by the user.</summary>
/// <param name="Id">Stable id, "launcher:appid".</param>
/// <param name="ExecutablePath">The game's main program, when known. Used for per-game settings and session detection.</param>
/// <param name="LaunchUri">The launcher's own start link (steam://…), or null to start <see cref="ExecutablePath"/>.</param>
/// <param name="HeroPath">A wide local picture from the launcher's cache, when one exists.</param>
/// <param name="LogoPath">The game's title as a transparent picture, when one exists.</param>
/// <param name="ArtPath">A local cover or logo image from the launcher's cache, when one exists.</param>
public sealed record GameInfo(
    string Id,
    string Name,
    GameLauncher Launcher,
    string InstallPath,
    string? ExecutablePath,
    long? SizeBytes,
    string? LaunchUri,
    string? StoreUri,
    string? ArtPath = null,
    string? HeroPath = null,
    string? LogoPath = null)
{
    public string LauncherName => GameLaunchers.DisplayName(Launcher);

    public bool CanLaunch => LaunchUri is not null || ExecutablePath is not null;

    /// <summary>Lower-case file name without extension, used to recognise the game's process.</summary>
    public string? ProcessName => ExecutablePath is null ? null : Path.GetFileNameWithoutExtension(ExecutablePath).ToLowerInvariant();
}

public static class GameLaunchers
{
    public static string DisplayName(GameLauncher launcher) => launcher switch
    {
        GameLauncher.Steam => "Steam",
        GameLauncher.Epic => "Epic Games",
        GameLauncher.Gog => "GOG",
        GameLauncher.Xbox => "Xbox / Game Pass",
        GameLauncher.BattleNet => "Battle.net",
        GameLauncher.EA => "EA app",
        GameLauncher.Ubisoft => "Ubisoft Connect",
        GameLauncher.Riot => "Riot Games",
        GameLauncher.Roblox => "Roblox",
        _ => "Added by you",
    };
}

/// <summary>Finds installed games. Each launcher is read from its own files; nothing is installed or changed.</summary>
public interface IGameLibraryScanner
{
    Task<IReadOnlyList<GameInfo>> ScanAsync(IReadOnlyList<CustomGame> custom, CancellationToken cancellationToken = default);
}

/// <summary>A game the user added by choosing its program.</summary>
public sealed class CustomGame
{
    public string Name { get; set; } = string.Empty;

    public string ExecutablePath { get; set; } = string.Empty;
}

// ====================================================================== Per-game settings

/// <summary>Windows' per-app graphics preference (Settings › Display › Graphics).</summary>
public enum GpuPreference
{
    /// <summary>Let Windows decide.</summary>
    Default = 0,
    PowerSaving = 1,
    HighPerformance = 2,
}

/// <summary>The "Override high DPI scaling behaviour" compatibility option.</summary>
public enum DpiOverride
{
    None,
    Application,
    System,
    SystemEnhanced,
}

/// <summary>CPU priority Windows gives the game every time it starts.</summary>
public enum GamePriority
{
    Normal,
    AboveNormal,
    High,
}

/// <param name="Priority">Applies to every program with the same file name (Windows stores it by name).</param>
public sealed record GameSettings(GpuPreference Gpu, bool DisableFullscreenOptimizations, DpiOverride Dpi, GamePriority Priority)
{
    public static GameSettings Default { get; } = new(GpuPreference.Default, false, DpiOverride.None, GamePriority.Normal);

    public bool IsDefault => this == Default;
}

/// <summary>Windows' global graphics options (Settings › Display › Graphics › Default graphics settings).</summary>
public sealed record GlobalGraphicsSettings(bool WindowedOptimizations, bool VariableRefreshRate);

/// <summary>Reads and writes the Windows settings behind per-game options. Every option is a standard Windows setting.</summary>
public interface IGameSettingsStore
{
    GameSettings Read(string executablePath);

    /// <summary>Writes the settings. Options set back to their default are removed, leaving no trace.</summary>
    GameSettingsResult Write(string executablePath, GameSettings settings);

    GlobalGraphicsSettings ReadGlobal();

    GameSettingsResult WriteGlobal(GlobalGraphicsSettings settings);
}

public sealed record GameSettingsResult(bool Succeeded, string Message);

/// <summary>
/// Text formats Windows uses for per-app settings. Kept separate so they can be tested: other values in the same
/// strings (written by Windows or other tools) are always preserved.
/// </summary>
public static class GameSettingsFormat
{
    public const string DisableFullscreenOptimizationsFlag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
    private static readonly string[] DpiFlags = ["HIGHDPIAWARE", "DPIUNAWARE", "GDIDPISCALING"];

    /// <summary>Parses "Key=Value;Key=Value;" (UserGpuPreferences) into ordered pairs.</summary>
    public static List<KeyValuePair<string, string>> ParsePairs(string? text)
    {
        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var part in (text ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = part.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                pairs.Add(new(part[..separator].Trim(), part[(separator + 1)..].Trim()));
            }
        }

        return pairs;
    }

    public static string? GetPair(string? text, string key)
        => ParsePairs(text).Where(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).FirstOrDefault();

    /// <summary>Sets or removes (null) one key, keeping every other pair. Returns null when nothing is left.</summary>
    public static string? SetPair(string? text, string key, string? value)
    {
        var pairs = ParsePairs(text).Where(p => !string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (value is not null)
        {
            pairs.Add(new(key, value));
        }

        return pairs.Count == 0 ? null : string.Concat(pairs.Select(p => $"{p.Key}={p.Value};"));
    }

    public static GpuPreference ParseGpu(string? text)
        => int.TryParse(GetPair(text, "GpuPreference"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 2
            ? (GpuPreference)v
            : GpuPreference.Default;

    /// <summary>Splits a compatibility layer string ("~ FLAG FLAG") into its flags.</summary>
    public static List<string> ParseLayers(string? text)
        => (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(f => f is not ("~" or "$"))
            .ToList();

    public static bool HasFullscreenOptimizationsDisabled(string? layers)
        => ParseLayers(layers).Contains(DisableFullscreenOptimizationsFlag, StringComparer.OrdinalIgnoreCase);

    public static DpiOverride ParseDpi(string? layers)
    {
        var flags = ParseLayers(layers).Select(f => f.ToUpperInvariant()).ToHashSet();
        return flags.Contains("GDIDPISCALING") && flags.Contains("DPIUNAWARE") ? DpiOverride.SystemEnhanced
            : flags.Contains("DPIUNAWARE") ? DpiOverride.System
            : flags.Contains("HIGHDPIAWARE") ? DpiOverride.Application
            : DpiOverride.None;
    }

    /// <summary>Builds the layer string with avgstef's two options set, keeping other flags (for example "WIN7RTM").</summary>
    public static string? BuildLayers(string? existing, bool disableFullscreenOptimizations, DpiOverride dpi)
    {
        var flags = ParseLayers(existing)
            .Where(f => !string.Equals(f, DisableFullscreenOptimizationsFlag, StringComparison.OrdinalIgnoreCase)
                        && !DpiFlags.Contains(f, StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (disableFullscreenOptimizations)
        {
            flags.Add(DisableFullscreenOptimizationsFlag);
        }

        flags.AddRange(dpi switch
        {
            DpiOverride.Application => new[] { "HIGHDPIAWARE" },
            DpiOverride.System => new[] { "DPIUNAWARE" },
            DpiOverride.SystemEnhanced => new[] { "GDIDPISCALING", "DPIUNAWARE" },
            _ => Array.Empty<string>(),
        });
        return flags.Count == 0 ? null : "~ " + string.Join(' ', flags);
    }

    /// <summary>Windows' CpuPriorityClass values for Image File Execution Options.</summary>
    public static int? PriorityClass(GamePriority priority) => priority switch
    {
        GamePriority.High => 3,
        GamePriority.AboveNormal => 6,
        _ => null,
    };

    public static GamePriority ParsePriority(object? value) => value switch
    {
        3 => GamePriority.High,
        6 => GamePriority.AboveNormal,
        _ => GamePriority.Normal,
    };
}

// ====================================================================== Game Boost and sessions

/// <summary>Windows' power plan GUIDs used by Game Boost and the expert tweaks.</summary>
public static class PowerPlanIds
{
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string UltimateTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

    /// <summary>avgstef's own copy of Ultimate Performance, so it can be found again and removed.</summary>
    public const string UltimateCopy = "6d4a5f1e-2b7c-4e9a-8c3d-1f0e9b7a5c21";
}

public enum BoostPowerPlan
{
    KeepCurrent,
    HighPerformance,
    UltimatePerformance,
}

/// <summary>Gaming options, saved in gaming.json next to the settings.</summary>
public sealed class GamingConfig
{
    public const int MaxCustomGames = 200;
    public const int MaxAppsToClose = 30;

    /// <summary>Apply Game Boost while a game runs.</summary>
    public bool BoostEnabled { get; set; }

    /// <summary>Boost every game in the library; otherwise only <see cref="BoostGameIds"/>.</summary>
    public bool BoostAllGames { get; set; } = true;

    public List<string> BoostGameIds { get; set; } = [];

    public BoostPowerPlan PowerPlan { get; set; } = BoostPowerPlan.HighPerformance;

    /// <summary>Process names (without .exe) asked to close when a boosted game starts.</summary>
    public List<string> AppsToClose { get; set; } = [];

    /// <summary>Use Windows' own "Pause updates" during the game (24 hours at most, put back afterwards).</summary>
    public bool PauseWindowsUpdate { get; set; }

    /// <summary>Hold avgstef's own update checks, automatic installs and reminders while a game runs.</summary>
    public bool PauseAvgstefBackgroundWork { get; set; } = true;

    /// <summary>Record CPU, GPU and memory use during every detected game and show a report afterwards.</summary>
    public bool RecordSessions { get; set; } = true;

    /// <summary>Count the frames of every session as well. Needs administrator rights; without them the report says so.</summary>
    public bool RecordFrames { get; set; } = true;

    public List<CustomGame> CustomGames { get; set; } = [];

    /// <summary>Library entries that are not games (for example Wallpaper Engine): never detected as a game session.</summary>
    public List<string> IgnoredGameIds { get; set; } = [.. GamingRules.DefaultIgnoredGameIds];

    /// <summary>Executable chosen by the user for library games whose main program was guessed wrongly.</summary>
    public Dictionary<string, string> ExecutableOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Refresh rate to use while a game runs, by game id. It is put back when the game closes.</summary>
    public Dictionary<string, int> RefreshRates { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Games that always get a clean match, without avgstef's overlay, crosshair and fan driver.</summary>
    public List<string> CleanGames { get; set; } = [];

    /// <summary>Video chosen by the user for a game's picture, by game id.</summary>
    public Dictionary<string, string> Clips { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public GamingConfig Clone() => new()
    {
        RefreshRates = new Dictionary<string, int>(RefreshRates, StringComparer.OrdinalIgnoreCase),
        Clips = new Dictionary<string, string>(Clips, StringComparer.OrdinalIgnoreCase),
        BoostEnabled = BoostEnabled,
        BoostAllGames = BoostAllGames,
        BoostGameIds = [.. BoostGameIds],
        PowerPlan = PowerPlan,
        AppsToClose = [.. AppsToClose],
        PauseWindowsUpdate = PauseWindowsUpdate,
        PauseAvgstefBackgroundWork = PauseAvgstefBackgroundWork,
        RecordSessions = RecordSessions,
        RecordFrames = RecordFrames,
        CleanGames = [.. CleanGames],
        IgnoredGameIds = [.. IgnoredGameIds],
        CustomGames = CustomGames.Select(c => new CustomGame { Name = c.Name, ExecutablePath = c.ExecutablePath }).ToList(),
        ExecutableOverrides = new Dictionary<string, string>(ExecutableOverrides, StringComparer.OrdinalIgnoreCase),
    };

    /// <summary>Repairs values from a hand-edited or damaged file instead of trusting them.</summary>
    public void Normalize()
    {
        if (!Enum.IsDefined(PowerPlan))
        {
            PowerPlan = BoostPowerPlan.HighPerformance;
        }

        BoostGameIds = (BoostGameIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToList();
        AppsToClose = (AppsToClose ?? []).Select(GamingRules.CleanProcessName).OfType<string>()
            .Where(n => !GamingRules.IsProtectedProcess(n))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxAppsToClose).ToList();
        CleanGames = (CleanGames ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToList();
        IgnoredGameIds = (IgnoredGameIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Take(1000).ToList();
        CustomGames = (CustomGames ?? [])
            .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.ExecutablePath) && c.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Select(c => new CustomGame { Name = string.IsNullOrWhiteSpace(c.Name) ? Path.GetFileNameWithoutExtension(c.ExecutablePath) : c.Name.Trim(), ExecutablePath = c.ExecutablePath.Trim() })
            .DistinctBy(c => c.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .Take(MaxCustomGames).ToList();
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in ExecutableOverrides ?? new Dictionary<string, string>())
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && pair.Value is not null && pair.Value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                overrides[pair.Key] = pair.Value;
            }
        }

        ExecutableOverrides = overrides;
        RefreshRates = (RefreshRates ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Key) && p.Value is >= 24 and <= 1000).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        Clips = (Clips ?? []).Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value)).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
    }
}

public static class GamingRules
{
    /// <summary>Steam apps that run in the background all day and are not games: Wallpaper Engine, Lossless Scaling, Soundpad.</summary>
    public static IReadOnlyList<string> DefaultIgnoredGameIds { get; } = ["steam:431960", "steam:993090", "steam:629520"];

    /// <summary>Processes Game Boost will never close, whatever the list says.</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "csrss", "winlogon", "wininit", "services", "lsass", "smss", "svchost", "system", "idle", "registry",
        "fontdrvhost", "sihost", "ctfmon", "taskhostw", "runtimebroker", "searchhost", "startmenuexperiencehost", "shellexperiencehost",
        "securityhealthservice", "securityhealthsystray", "msmpeng", "nissrv", "audiodg", "conhost", "avgstef", "steam", "steamwebhelper",
        "epicgameslauncher", "battle.net", "eadesktop", "upc", "galaxyclient", "riotclientservices", "xboxpcapp", "gamingservices",
        "easyanticheat", "beservice", "vgc", "vgtray", "faceit", "faceitclient",
    };

    public static bool IsProtectedProcess(string name) => Protected.Contains(name);

    /// <summary>"Discord.exe" → "discord"; null for anything that is not a plain process name.</summary>
    public static string? CleanProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return trimmed.Length is > 0 and <= 64 && trimmed.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' or ' ')
            ? trimmed.ToLowerInvariant()
            : null;
    }
}

/// <summary>Whether a game is running right now; other services hold background work while it is.</summary>
public interface IGameSessionState
{
    bool IsGameRunning { get; }

    /// <summary>True while avgstef's own background work (update checks, installs, reminders) should wait.</summary>
    bool HoldBackgroundWork { get; }
}

/// <summary>One sample taken during a game.</summary>
public readonly record struct SessionSample(double? Cpu, double? Gpu, double? Memory, double? GpuTemperature);

/// <summary>A finished game session with its figures.</summary>
public sealed class GameSessionReport
{
    public string GameId { get; set; } = string.Empty;

    public string GameName { get; set; } = string.Empty;

    public DateTimeOffset Started { get; set; }

    public DateTimeOffset Ended { get; set; }

    public bool Boosted { get; set; }

    public int Samples { get; set; }

    public double? CpuAverage { get; set; }

    public double? CpuPeak { get; set; }

    public double? GpuAverage { get; set; }

    public double? GpuPeak { get; set; }

    public double? MemoryAverage { get; set; }

    public double? MemoryPeak { get; set; }

    public double? GpuTemperatureAverage { get; set; }

    public double? GpuTemperaturePeak { get; set; }

    /// <summary>Share of samples (0–100) where the processor was above 90%.</summary>
    public double? CpuSaturatedPercent { get; set; }

    /// <summary>Share of samples (0–100) where the graphics card was above 95%.</summary>
    public double? GpuSaturatedPercent { get; set; }

    /// <summary>Frames per second while the game was in front, or null when they could not be measured.</summary>
    public double? FpsAverage { get; set; }

    public double? FpsLow1 { get; set; }

    public double? StuttersPerMinute { get; set; }

    public double MeasuredSeconds { get; set; }

    /// <summary>Why there are no frame rates.</summary>
    public string? FpsNote { get; set; }

    public string? DriverVersion { get; set; }

    /// <summary>The performance profile that was in use when the game closed.</summary>
    public string? Profile { get; set; }

    /// <summary>For example 2560 × 1440 at 144 Hz.</summary>
    public string? Screen { get; set; }

    public string? WindowsBuild { get; set; }

    /// <summary>How it went compared with earlier sessions; null when nothing was clearly different.</summary>
    public string? Comparison { get; set; }

    public List<string> Findings { get; set; } = [];

    public TimeSpan Duration => Ended - Started;
}

public static class SessionAnalysis
{
    public const int MaxSamples = 4 * 60 * 60 / 3; // four hours at one sample every three seconds

    /// <summary>Summarises samples into a report with plain-language findings. Only measured values are reported.</summary>
    public static GameSessionReport Summarize(string gameId, string gameName, DateTimeOffset started, DateTimeOffset ended, bool boosted, IReadOnlyList<SessionSample> samples)
    {
        static (double? Avg, double? Peak) Stats(IEnumerable<double?> values)
        {
            var list = values.OfType<double>().ToList();
            return list.Count == 0 ? (null, null) : (Math.Round(list.Average(), 1), Math.Round(list.Max(), 1));
        }

        static double? Share(IEnumerable<double?> values, double threshold)
        {
            var list = values.OfType<double>().ToList();
            return list.Count == 0 ? null : Math.Round(100.0 * list.Count(v => v > threshold) / list.Count, 0);
        }

        var cpu = Stats(samples.Select(s => s.Cpu));
        var gpu = Stats(samples.Select(s => s.Gpu));
        var memory = Stats(samples.Select(s => s.Memory));
        var temperature = Stats(samples.Select(s => s.GpuTemperature));
        var report = new GameSessionReport
        {
            GameId = gameId,
            GameName = gameName,
            Started = started,
            Ended = ended,
            Boosted = boosted,
            Samples = samples.Count,
            CpuAverage = cpu.Avg,
            CpuPeak = cpu.Peak,
            GpuAverage = gpu.Avg,
            GpuPeak = gpu.Peak,
            MemoryAverage = memory.Avg,
            MemoryPeak = memory.Peak,
            GpuTemperatureAverage = temperature.Avg,
            GpuTemperaturePeak = temperature.Peak,
            CpuSaturatedPercent = Share(samples.Select(s => s.Cpu), 90),
            GpuSaturatedPercent = Share(samples.Select(s => s.Gpu), 95),
        };
        report.Findings = Findings(report);
        return report;
    }

    internal static List<string> Findings(GameSessionReport r)
    {
        var findings = new List<string>();
        if (r.Samples < 5)
        {
            findings.Add("The session was too short for reliable figures.");
            return findings;
        }

        if (r.GpuAverage is null)
        {
            findings.Add("Windows did not report graphics card load, so GPU figures are missing.");
        }

        if (r.CpuSaturatedPercent >= 40 && (r.GpuAverage is null || r.GpuAverage < 80))
        {
            findings.Add($"The processor was nearly maxed out {r.CpuSaturatedPercent:0}% of the time while the graphics card had room to spare: the game was limited by the CPU. Closing background apps or lowering CPU-heavy settings (view distance, crowds, physics) helps.");
        }
        else if (r.GpuSaturatedPercent >= 50)
        {
            findings.Add($"The graphics card was fully used {r.GpuSaturatedPercent:0}% of the time: the game was limited by the GPU, which is normal for demanding games. Lower resolution, shadows or ray tracing for more frames per second.");
        }
        else if (r.GpuAverage is < 60 && r.CpuAverage is < 60)
        {
            findings.Add("Neither the processor nor the graphics card was busy: the game was probably capped (V-Sync or a frame limit) or waiting on something else, such as disk or network.");
        }

        if (r.MemoryPeak >= 92)
        {
            findings.Add($"Memory peaked at {r.MemoryPeak:0}%: Windows may have moved data to disk, which causes stutter. Close browsers and other apps before playing.");
        }

        if (r.GpuTemperaturePeak >= 85)
        {
            findings.Add($"The graphics card reached {r.GpuTemperaturePeak:0} °C. That is hot; check case airflow and dust, or use a more aggressive fan curve.");
        }

        if (findings.Count == 0)
        {
            findings.Add("No bottleneck stood out: the PC handled this game comfortably.");
        }

        return findings;
    }
}

// ====================================================================== Display

/// <summary>A connected display and its modes, as Windows reports them.</summary>
public sealed record DisplayInfo(
    string DeviceName,
    string FriendlyName,
    bool IsPrimary,
    int Width,
    int Height,
    int CurrentRefreshRate,
    IReadOnlyList<int> AvailableRefreshRates,
    bool? HdrSupported,
    bool? HdrEnabled,
    int? BitsPerColor)
{
    public int MaxRefreshRate => AvailableRefreshRates.Count == 0 ? CurrentRefreshRate : AvailableRefreshRates.Max();

    /// <summary>True when the display runs noticeably below its best refresh rate at the current resolution.</summary>
    public bool IsBelowMaximum => MaxRefreshRate - CurrentRefreshRate >= 5;
}

public interface IDisplayService
{
    IReadOnlyList<DisplayInfo> List();

    /// <summary>Changes the refresh rate at the current resolution after Windows confirms the mode is valid.</summary>
    GameSettingsResult SetRefreshRate(string deviceName, int refreshRate);

    /// <summary>Changes the refresh rate for now only: nothing is saved, so a restart always brings the saved rate back.</summary>
    GameSettingsResult SetTemporaryRefreshRate(string deviceName, int refreshRate) => new(false, "Temporary changes are not supported here.");
}

// ====================================================================== Network

/// <summary>A region with a stable public endpoint used to measure latency.</summary>
public sealed record LatencyTarget(string Id, string Name, string Host, int Port);

public static class LatencyTargets
{
    /// <summary>AWS regional DynamoDB endpoints: the same data centres many game servers run in, and they accept HTTPS connections everywhere.</summary>
    public static IReadOnlyList<LatencyTarget> Regions { get; } =
    [
        new("eu-central", "Europe · Frankfurt", "dynamodb.eu-central-1.amazonaws.com", 443),
        new("eu-west", "Europe · Ireland", "dynamodb.eu-west-1.amazonaws.com", 443),
        new("eu-north", "Europe · Stockholm", "dynamodb.eu-north-1.amazonaws.com", 443),
        new("eu-south", "Europe · Milan", "dynamodb.eu-south-1.amazonaws.com", 443),
        new("us-east", "North America · Virginia", "dynamodb.us-east-1.amazonaws.com", 443),
        new("us-west", "North America · Oregon", "dynamodb.us-west-2.amazonaws.com", 443),
        new("sa-east", "South America · São Paulo", "dynamodb.sa-east-1.amazonaws.com", 443),
        new("me-south", "Middle East · Bahrain", "dynamodb.me-south-1.amazonaws.com", 443),
        new("ap-northeast", "Asia · Tokyo", "dynamodb.ap-northeast-1.amazonaws.com", 443),
        new("ap-southeast", "Asia · Singapore", "dynamodb.ap-southeast-1.amazonaws.com", 443),
        new("ap-south", "Asia · Mumbai", "dynamodb.ap-south-1.amazonaws.com", 443),
        new("au", "Oceania · Sydney", "dynamodb.ap-southeast-2.amazonaws.com", 443),
    ];

    public static IReadOnlyList<(string Name, string Address)> DnsServers { get; } =
    [
        ("Cloudflare", "1.1.1.1"),
        ("Google", "8.8.8.8"),
        ("Quad9", "9.9.9.9"),
        ("OpenDNS", "208.67.222.222"),
        ("AdGuard", "94.140.14.14"),
    ];

    /// <summary>Popular names used for the DNS test (game services and big sites).</summary>
    public static IReadOnlyList<string> DnsTestNames { get; } =
    [
        "store.steampowered.com", "www.epicgames.com", "www.ea.com", "www.xbox.com", "discord.com",
        "www.twitch.tv", "www.youtube.com", "www.riotgames.com", "www.ubisoft.com", "www.microsoft.com",
    ];
}

/// <summary>Round-trip times in milliseconds; null entries are lost or timed-out attempts.</summary>
public sealed record LatencyResult(string Target, IReadOnlyList<double?> Samples, string? Error = null)
{
    public double? Average => Received.Count == 0 ? null : Math.Round(Received.Average(), 1);

    public double? Minimum => Received.Count == 0 ? null : Math.Round(Received.Min(), 1);

    public double? Maximum => Received.Count == 0 ? null : Math.Round(Received.Max(), 1);

    /// <summary>Average change between consecutive replies: how uneven the connection is.</summary>
    public double? Jitter
    {
        get
        {
            var received = Received;
            if (received.Count < 2)
            {
                return null;
            }

            var total = 0.0;
            for (var i = 1; i < received.Count; i++)
            {
                total += Math.Abs(received[i] - received[i - 1]);
            }

            return Math.Round(total / (received.Count - 1), 1);
        }
    }

    public double LossPercent => Samples.Count == 0 ? 100 : Math.Round(100.0 * Samples.Count(s => s is null) / Samples.Count, 0);

    private List<double> Received => Samples.OfType<double>().ToList();

    /// <summary>Plain-language grade for online games.</summary>
    public string Quality => Average switch
    {
        null => "No reply",
        _ when LossPercent >= 5 => "Packet loss",
        < 30 => "Excellent",
        < 60 => "Good",
        < 100 => "Playable",
        _ => "High",
    };
}

public interface INetworkProbe
{
    /// <summary>ICMP ping (like the ping command).</summary>
    Task<LatencyResult> PingAsync(string name, string host, int count, CancellationToken cancellationToken = default);

    /// <summary>Time to open a TCP connection, which works where ping is blocked.</summary>
    Task<LatencyResult> ConnectAsync(LatencyTarget target, int count, CancellationToken cancellationToken = default);

    /// <summary>Median DNS lookup time against one server, in milliseconds.</summary>
    Task<LatencyResult> DnsAsync(string name, string serverAddress, IReadOnlyList<string> names, CancellationToken cancellationToken = default);

    /// <summary>The default gateway (your router), when there is one.</summary>
    string? FindGateway();
}

// ====================================================================== Input

/// <summary>One controller's state from XInput. Sticks are -1…1, triggers 0…1.</summary>
public sealed record GamepadState(
    int Index,
    ushort Buttons,
    double LeftX,
    double LeftY,
    double RightX,
    double RightY,
    double LeftTrigger,
    double RightTrigger,
    uint Packet)
{
    public bool IsPressed(GamepadButton button) => (Buttons & (ushort)button) != 0;

    /// <summary>How far a stick is from centre (0…1).</summary>
    public static double Magnitude(double x, double y) => Math.Min(1, Math.Sqrt((x * x) + (y * y)));
}

[Flags]
public enum GamepadButton : ushort
{
    DPadUp = 0x0001,
    DPadDown = 0x0002,
    DPadLeft = 0x0004,
    DPadRight = 0x0008,
    Start = 0x0010,
    Back = 0x0020,
    LeftThumb = 0x0040,
    RightThumb = 0x0080,
    LeftShoulder = 0x0100,
    RightShoulder = 0x0200,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Y = 0x8000,
}

public interface IGamepadReader
{
    /// <summary>The state of controller 0–3, or null when none is connected there.</summary>
    GamepadState? Read(int index);

    /// <summary>Rumble strength 0…1 for the left (low-frequency) and right (high-frequency) motors.</summary>
    bool Vibrate(int index, double left, double right);
}

// ====================================================================== Processes, power and temperatures

/// <param name="Path">Full program path when Windows lets avgstef read it, else null.</param>
public sealed record RunningProcess(int Id, string Name, string? Path);

public interface IRunningProcesses
{
    IReadOnlyList<RunningProcess> Snapshot();

    /// <summary>Asks every window of the named app to close, like clicking its X. Never force-kills. Returns how many were asked.</summary>
    int RequestClose(string processName);
}

public interface IPowerPlanSwitcher
{
    Task<Guid?> GetActiveAsync(CancellationToken cancellationToken = default);

    /// <summary>Activates the plan; for Ultimate Performance avgstef's copy is created first if needed. Returns null on success or an error.</summary>
    Task<string?> ActivateAsync(BoostPowerPlan plan, CancellationToken cancellationToken = default);

    Task<string?> ActivateAsync(Guid plan, CancellationToken cancellationToken = default);
}

/// <summary>Graphics card temperature in °C where the driver reports it (NVIDIA through NVML), else null.</summary>
public interface IGpuTemperatureSource
{
    double? Sample();
}
