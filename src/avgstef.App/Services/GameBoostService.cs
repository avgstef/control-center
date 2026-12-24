using avgstef.Core.Formatting;
using System.Globalization;
using System.IO;
using System.Security;
using System.Windows.Threading;
using avgstef.Core.Results;
using avgstef.Core.Activity;
using avgstef.Core.Gaming;
using avgstef.Core.Monitoring;
using avgstef.Core.Notifications;
using avgstef.Core.Optimization;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Recognises when a game from the library is running, applies Game Boost (power plan, closing chosen apps, pausing
/// Windows Update) and records a session report. Everything Boost changes is written to a state file first and put
/// back when the game closes, when avgstef exits, or on the next start after a crash or power loss.
/// </summary>
public sealed class GameBoostService : IGameSessionState, IDisposable
{
    internal static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(3);

    /// <summary>Windows Update's own "Pause updates" values (Settings › Windows Update).</summary>
    internal const string PauseKey = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

    internal static readonly string[] PauseStartValues = ["PauseUpdatesStartTime", "PauseFeatureUpdatesStartTime", "PauseQualityUpdatesStartTime"];
    internal static readonly string[] PauseEndValues = ["PauseUpdatesExpiryTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesEndTime"];

    private readonly IGameLibraryScanner _scanner;
    private readonly IRunningProcesses _processes;
    private readonly IPowerPlanSwitcher _power;
    private readonly IRegistryAccess _registry;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IPerformanceSource _performance;
    private readonly LiveMonitorService _monitor;
    private readonly GamingConfigStore _config;
    private readonly GameSessionStore _sessions;
    private readonly BoostStateStore _boostState;
    private readonly INotificationService _notifications;
    private readonly IActivityLog _activity;
    private readonly TimeProvider _time;
    private readonly ILogger<GameBoostService> _logger;
    private readonly IGpuLoadSource? _gpu;
    private readonly IGpuTemperatureSource? _temperature;

    private DispatcherTimer? _timer;
    private IReadOnlyList<GameInfo> _scanned = [];
    private IReadOnlyList<GameInfo> _games = [];
    private ActiveSession? _session;
    private bool _ticking;
    private bool _disposed;

    public GameBoostService(
        IGameLibraryScanner scanner,
        IRunningProcesses processes,
        IPowerPlanSwitcher power,
        IRegistryAccess registry,
        ISystemInfoProvider systemInfo,
        IPerformanceSource performance,
        LiveMonitorService monitor,
        GamingConfigStore config,
        GameSessionStore sessions,
        BoostStateStore boostState,
        INotificationService notifications,
        IActivityLog activity,
        TimeProvider time,
        ILogger<GameBoostService> logger,
        IGpuLoadSource? gpu = null,
        IGpuTemperatureSource? temperature = null)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _performance = performance ?? throw new ArgumentNullException(nameof(performance));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _boostState = boostState ?? throw new ArgumentNullException(nameof(boostState));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _gpu = gpu;
        _temperature = temperature;
        _config.Changed += (_, _) => ApplyConfigToLibrary();
    }

    /// <summary>Raised on the UI thread when the library, the running game or the boost state changes.</summary>
    public event EventHandler? StateChanged;

    /// <summary>The library with your chosen programs applied, sorted by name.</summary>
    public IReadOnlyList<GameInfo> Games => _games;

    /// <summary>The game has closed and its report is not finished yet.</summary>
    public bool IsReporting { get; private set; }

    /// <summary>The programs of the running game.</summary>
    public IReadOnlySet<int> ActiveProcesses { get; private set; } = new HashSet<int>();

    /// <summary>Raised on the UI thread before the report of a session is saved, so that others can add what they measured.</summary>
    public event EventHandler<GameSessionReport>? Reporting;

    public bool IsScanning { get; private set; }

    public bool HasScanned { get; private set; }

    public bool IsGameRunning => _session is not null;

    public bool HoldBackgroundWork => _session is not null && _config.Current.PauseAvgstefBackgroundWork;

    public bool IsBoostActive => _session?.Boost is not null;

    public GameInfo? ActiveGame => _session?.Game;

    public DateTimeOffset? ActiveSince => _session?.Started;

    /// <summary>What Game Boost did for the running game, in plain words.</summary>
    public string? BoostSummary => _session?.BoostSummary;

    /// <summary>Starts watching for games. Puts back anything a previous, interrupted boost changed.</summary>
    public async Task StartAsync()
    {
        if (_timer is not null)
        {
            return;
        }

        if (_boostState.Load() is { } leftover)
        {
            _logger.LogWarning("Restoring Game Boost changes left from an interrupted session ({Game})", leftover.GameName);
            await RestoreAsync(leftover);
            _notifications.Post(NotificationSeverity.Info, "Game Boost settings restored",
                $"avgstef closed while {leftover.GameName} was boosted. The power plan and Windows Update pause were put back.");
        }

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _timer.Tick += async (_, _) => await SafeTickAsync();
        _timer.Start();
        await RescanAsync();
    }

    /// <summary>Re-reads every launcher's game list.</summary>
    public async Task RescanAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        StateChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            _scanned = await _scanner.ScanAsync(_config.Current.CustomGames);
            HasScanned = true;
            ApplyConfigToLibrary();
            _logger.LogInformation("Game library: {Count} games", _scanned.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(ex, "Game library scan failed");
        }
        finally
        {
            IsScanning = false;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Applies chosen programs to the scanned library.</summary>
    internal void ApplyConfigToLibrary()
    {
        var overrides = _config.Current.ExecutableOverrides;
        _games = _scanned
            .Select(g => overrides.TryGetValue(g.Id, out var exe) && File.Exists(exe) ? g with { ExecutablePath = exe } : g)
            .ToList();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void SetLibraryForTests(IReadOnlyList<GameInfo> games)
    {
        _scanned = games;
        HasScanned = true;
        ApplyConfigToLibrary();
    }

    private async Task SafeTickAsync()
    {
        if (_ticking || _disposed)
        {
            return;
        }

        _ticking = true;
        try
        {
            await TickAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A timer callback must never bring the app down; log and try again next tick.
            _logger.LogError(ex, "Game detection step failed");
        }
        finally
        {
            _ticking = false;
        }
    }

    /// <summary>One detection step: start, sample or end a session.</summary>
    internal async Task TickAsync()
    {
        var config = _config.Current;
        var processes = await Task.Run(_processes.Snapshot);
        var ignored = config.IgnoredGameIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_session is null)
        {
            var game = FindRunningGame(processes, _games.Where(g => !ignored.Contains(g.Id)).ToList());
            if (game is not null)
            {
                await BeginSessionAsync(game, config);
            }

            return;
        }

        ActiveProcesses = processes.Where(p => Belongs(p, _session.Game)).Select(p => p.Id).ToHashSet();
        if (ActiveProcesses.Count == 0)
        {
            // Wait one more tick before ending: some games restart their process (launcher → game).
            _session.MissedTicks++;
            if (_session.MissedTicks >= 2)
            {
                await EndSessionAsync();
            }

            return;
        }

        _session.MissedTicks = 0;
        if (config.RecordSessions && _session.Samples.Count < SessionAnalysis.MaxSamples)
        {
            // The graphics load query (WMI) costs more than the rest, so it runs every other sample to stay out of the game's way.
            _session.Samples.Add(await TakeSampleAsync(sampleGpu: _session.Samples.Count % 2 == 0));
        }
    }

    /// <summary>The first library game with a running process inside its folder (or, for games you added, its exact program).</summary>
    internal static GameInfo? FindRunningGame(IReadOnlyList<RunningProcess> processes, IReadOnlyList<GameInfo> games)
    {
        foreach (var game in games)
        {
            var folder = UsableFolder(game);
            if (processes.Any(p => Belongs(p, game, folder)))
            {
                return game;
            }
        }

        return null;
    }

    private static bool Belongs(RunningProcess process, GameInfo game) => Belongs(process, game, UsableFolder(game));

    private static bool Belongs(RunningProcess process, GameInfo game, string? folder)
    {
        if (process.Path is null)
        {
            return game.Launcher != GameLauncher.Custom && game.ProcessName is not null && string.Equals(process.Name, game.ProcessName, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(process.Path, game.ExecutablePath, StringComparison.OrdinalIgnoreCase)
            || (game.Launcher != GameLauncher.Custom && folder is not null
                && process.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                && !ExecutableGuess.IsSkippedName(process.Name + ".exe"));
    }

    /// <summary>The install folder with a trailing separator, or null when it is too broad to identify one game.</summary>
    internal static string? UsableFolder(GameInfo game)
    {
        var folder = game.InstallPath.TrimEnd('\\', '/');
        var root = Path.GetPathRoot(folder);
        if (string.IsNullOrEmpty(root) || folder.Length <= root.Length)
        {
            return null;
        }

        var depth = folder[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Length;
        string[] broad =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ];
        if (depth < 1 || broad.Any(b => b.Length > 0 && string.Equals(b.TrimEnd('\\'), folder, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return folder + "\\";
    }

    private async Task BeginSessionAsync(GameInfo game, GamingConfig config)
    {
        _session = new ActiveSession(game, _time.GetLocalNow());
        _logger.LogInformation("Game started: {Game}", game.Name);
        _activity.Record(ActivitySeverity.Info, $"Game started: {game.Name}");
        StateChanged?.Invoke(this, EventArgs.Empty);

        if (config.BoostEnabled && (config.BoostAllGames || config.BoostGameIds.Contains(game.Id, StringComparer.OrdinalIgnoreCase)))
        {
            await ApplyBoostAsync(_session, config);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task ApplyBoostAsync(ActiveSession session, GamingConfig config)
    {
        var state = new BoostState { GameName = session.Game.Name, Started = session.Started };
        var done = new List<string>();
        var skipped = new List<string>();

        if (config.PowerPlan != BoostPowerPlan.KeepCurrent)
        {
            var previous = await _power.GetActiveAsync();
            // Without knowing the plan from before, it could not come back after the game.
            var error = previous is null ? "The power plan was left alone, because Windows did not tell which one is in use" : await _power.ActivateAsync(config.PowerPlan);
            if (error is null)
            {
                state.PreviousPowerPlan = previous;
                _boostState.Save(state);
                done.Add(config.PowerPlan == BoostPowerPlan.UltimatePerformance ? "Ultimate Performance plan" : "High performance plan");
            }
            else
            {
                skipped.Add(error);
            }
        }

        if (config.PauseWindowsUpdate)
        {
            if (!_systemInfo.IsProcessElevated())
            {
                skipped.Add("Windows Update was not paused (needs avgstef to run as administrator)");
            }
            else
            {
                var paused = PauseWindowsUpdate(state);
                if (paused is null)
                {
                    _boostState.Save(state);
                    done.Add("Windows Update paused");
                }
                else
                {
                    skipped.Add(paused);
                }
            }
        }

        var closed = 0;
        foreach (var app in config.AppsToClose)
        {
            closed += _processes.RequestClose(app);
        }

        if (closed > 0)
        {
            done.Add($"{Amount.Of(closed, "app")} asked to close");
        }

        session.Boost = state;
        session.BoostSummary = done.Count == 0 ? "Game Boost had nothing to change." : string.Join(" · ", done);
        var detail = skipped.Count == 0 ? session.BoostSummary : $"{session.BoostSummary}. Not done: {string.Join("; ", skipped)}.";
        _activity.Record(ActivitySeverity.Success, $"Game Boost on for {session.Game.Name}", detail);
        _notifications.Post(NotificationSeverity.Success, $"Game Boost on: {session.Game.Name}", detail);
        if (state.PreviousPowerPlan is null && state.PreviousPauseValues is null)
        {
            _boostState.Clear();
        }
    }

    /// <summary>Uses Windows' own pause for 24 hours at most, so it ends by itself even if avgstef never runs again.</summary>
    internal string? PauseWindowsUpdate(BoostState state)
    {
        try
        {
            var now = _time.GetUtcNow();
            var end = now.AddHours(24);
            var existing = _registry.Read(RegistryHive.LocalMachine, PauseKey, "PauseUpdatesExpiryTime").Value as string;
            if (DateTimeOffset.TryParse(existing, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var already) && already >= end)
            {
                return "Windows Update was already paused by you, so it was left alone";
            }

            var previous = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var name in PauseStartValues.Concat(PauseEndValues))
            {
                previous[name] = _registry.Read(RegistryHive.LocalMachine, PauseKey, name).Value as string;
            }

            state.PreviousPauseValues = previous;
            _boostState.Save(state);
            var startText = now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            var endText = end.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            foreach (var name in PauseStartValues)
            {
                _registry.Write(RegistryHive.LocalMachine, PauseKey, name, RegistryValueType.String, startText);
            }

            foreach (var name in PauseEndValues)
            {
                _registry.Write(RegistryHive.LocalMachine, PauseKey, name, RegistryValueType.String, endText);
            }

            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            _logger.LogWarning(ex, "Could not pause Windows Update for the game");
            if (state.PreviousPauseValues is not null)
            {
                RestorePause(state.PreviousPauseValues);
                state.PreviousPauseValues = null;
            }

            return $"Windows Update could not be paused ({PlainError.Explain(ex)})";
        }
    }

    private async Task EndSessionAsync()
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        IsReporting = true;
        _session = null;
        if (session.Boost is { } boost)
        {
            await RestoreAsync(boost);
            _activity.Record(ActivitySeverity.Info, $"Game Boost off: {session.Game.Name}", "The power plan and Windows Update were put back. Closed apps stay closed.");
        }

        var ended = _time.GetLocalNow();
        _logger.LogInformation("Game closed: {Game} after {Minutes:0} min", session.Game.Name, (ended - session.Started).TotalMinutes);
        if (_config.Current.RecordSessions && session.Samples.Count > 0)
        {
            var report = SessionAnalysis.Summarize(session.Game.Id, session.Game.Name, session.Started, ended, session.Boost is not null, session.Samples);
            try
            {
                Reporting?.Invoke(this, report);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogError(ex, "The session report could not be completed; it is saved without frame rates");
            }

            _sessions.Add(report);
            if (report.Duration >= TimeSpan.FromMinutes(2))
            {
                _notifications.Post(NotificationSeverity.Info, $"Session report: {session.Game.Name}",
                    $"{FormatDuration(report.Duration)} played. {report.Comparison ?? report.Findings.FirstOrDefault()} Details are in Games, Sessions.");
            }
        }

        IsReporting = false;
        ActiveProcesses = new HashSet<int>();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts back what Game Boost changed. Safe to call twice; the state file is removed afterwards.</summary>
    internal async Task RestoreAsync(BoostState state)
    {
        if (state.PreviousPowerPlan is { } plan)
        {
            var error = await _power.ActivateAsync(plan).ConfigureAwait(false);
            if (error is not null)
            {
                _logger.LogWarning("Could not switch back to power plan {Plan}: {Error}", plan, error);
            }
        }

        if (state.PreviousPauseValues is { } pause)
        {
            RestorePause(pause);
        }

        _boostState.Clear();
    }

    private void RestorePause(Dictionary<string, string?> previous)
    {
        // The state file can be changed by any program, so only Windows Update's own pause values are ever written.
        foreach (var (name, value) in previous.Where(p => PauseStartValues.Contains(p.Key) || PauseEndValues.Contains(p.Key)))
        {
            try
            {
                if (value is null)
                {
                    _registry.DeleteValue(RegistryHive.LocalMachine, PauseKey, name);
                }
                else
                {
                    _registry.Write(RegistryHive.LocalMachine, PauseKey, name, RegistryValueType.String, value);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
            {
                _logger.LogWarning(ex, "Could not restore {Value}; Windows ends the pause itself within 24 hours", name);
            }
        }
    }

    private async Task<SessionSample> TakeSampleAsync(bool sampleGpu)
    {
        // While the window is open the live monitor is already sampling; reuse its figures instead of sampling twice.
        double? cpu;
        double? memory;
        if (_monitor.IsRunning && _monitor.Latest is { } latest && _time.GetUtcNow() - latest.Timestamp < TimeSpan.FromSeconds(10))
        {
            cpu = latest.CpuUsagePercent;
            memory = latest.Memory?.UsagePercent;
        }
        else
        {
            var sample = await Task.Run(_performance.Sample);
            cpu = sample.CpuUsagePercent;
            memory = sample.Memory?.UsagePercent;
        }

        double? gpu = _monitor.IsRunning && _monitor.GpuSamplingEnabled
            ? _monitor.LatestGpu
            : _gpu is null || !sampleGpu ? null : await Task.Run(_gpu.Sample);
        var temperature = _temperature is null ? null : await Task.Run(_temperature.Sample);
        return new SessionSample(cpu, gpu, memory, temperature);
    }

    internal static string FormatDuration(TimeSpan duration)
        => duration.TotalHours >= 1
            ? string.Create(CultureInfo.CurrentCulture, $"{(int)duration.TotalHours} h {duration.Minutes} min")
            : string.Create(CultureInfo.CurrentCulture, $"{Math.Max(1, (int)duration.TotalMinutes)} min");

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer?.Stop();
        if (_session?.Boost is { } boost)
        {
            // avgstef is closing during a boosted game: put everything back now (bounded wait, never on the UI context).
            try
            {
                Task.Run(() => RestoreAsync(boost)).Wait(TimeSpan.FromSeconds(8));
            }
            catch (AggregateException ex)
            {
                _logger.LogError(ex, "Restoring Game Boost on exit failed; it will be retried at the next start");
            }
        }
    }

    private sealed class ActiveSession(GameInfo game, DateTimeOffset started)
    {
        public GameInfo Game { get; } = game;

        public DateTimeOffset Started { get; } = started;

        public List<SessionSample> Samples { get; } = [];

        public int MissedTicks { get; set; }

        public BoostState? Boost { get; set; }

        public string? BoostSummary { get; set; }
    }
}
