using System.Diagnostics;
using System.IO;
using avgstef.App.Demo;
using avgstef.Core.Configuration;
using avgstef.Core.Notifications;
using avgstef.Core.Performance;
using avgstef.Core.SystemInfo;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>What the Performance page shows, once a second.</summary>
public sealed record PerformanceReading(GraphicsReading Graphics, double? ProcessorTemperature, IReadOnlyList<FanReading> Fans, double? WantedFan)
{
    public static PerformanceReading Empty { get; } = new(GraphicsReading.Empty, null, [], null);
}

/// <summary>
/// Uses a performance profile: fans, graphics card and Windows power mode. Changes are taken back when avgstef closes,
/// and by a small watchdog process when avgstef ends without closing. New clocks are only kept after a test.
/// </summary>
public sealed class PerformanceService : IDisposable
{
    private const double HottestInTest = 90;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly IGraphicsCard _card;
    private readonly IMotherboardFans _fans;
    private readonly IPowerModeSwitcher _power;
    private readonly IGraphicsStress _stress;
    private readonly PerformanceConfigStore _store;
    private readonly GameBoostService _boost;
    private readonly INotificationService _notifications;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<PerformanceService> _logger;
    private readonly PerformanceGuard _guard;
    private readonly FanGovernor _cardFan = new();
    private readonly Dictionary<string, FanGovernor> _boardFans = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _end = new();
    private readonly SemaphoreSlim _work = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private Task? _loop;
    private PerformanceProfile _profile = PerformanceProfiles.Create(PerformanceProfiles.Standard);
    private Dictionary<string, ExtraFan> _boardRules = [];
    private PowerMode? _powerBefore;
    private string? _gameProfile;
    private int _watchers;
    private volatile bool _fansOpen;
    private bool _testing;
    private bool _disposed;

    public PerformanceService(
        IGraphicsCard card,
        IMotherboardFans fans,
        IPowerModeSwitcher power,
        IGraphicsStress stress,
        PerformanceConfigStore store,
        GameBoostService boost,
        INotificationService notifications,
        IUiDispatcher dispatcher,
        IAppPaths paths,
        ILogger<PerformanceService> logger)
    {
        _card = card ?? throw new ArgumentNullException(nameof(card));
        _fans = fans ?? throw new ArgumentNullException(nameof(fans));
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _stress = stress ?? throw new ArgumentNullException(nameof(stress));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _notifications = notifications ?? throw new ArgumentNullException(nameof(notifications));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        ArgumentNullException.ThrowIfNull(paths);
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _guard = new PerformanceGuard(paths, logger);
    }

    /// <summary>A new reading, on the UI thread.</summary>
    public event EventHandler? Updated;

    /// <summary>Another profile is in use, or a profile was changed. On the UI thread.</summary>
    public event EventHandler? ProfileChanged;

    public PerformanceReading Latest { get; private set; } = PerformanceReading.Empty;

    /// <summary>The profile in use now; a running game can have its own.</summary>
    public PerformanceProfile Profile => _profile;

    public bool IsGameProfile => _gameProfile is not null;

    /// <summary>Why the last change did not work, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Why the motherboard fans cannot be used, or null.</summary>
    public string? FanProblem { get; private set; }

    public bool IsTesting => _testing;

    /// <summary>Looks at the hardware off the UI thread; the first time takes a moment.</summary>
    public Task<GraphicsLimits?> LimitsAsync() => Task.Run(() => _card.Limits);

    public async Task StartAsync()
    {
        var config = _store.Current;
        if (config.Trial is { } crashed)
        {
            _logger.LogWarning("The PC stopped while {Core}/{Memory} MHz were being tried", crashed.Core, crashed.Memory);
            _store.Update(c =>
            {
                c.Trial = null;
                c.Proven.RemoveAll(p => p.Core >= crashed.Core && p.Memory >= crashed.Memory);
                foreach (var profile in c.Profiles.Where(p => p.Graphics.IsOverclocked && !c.IsProven(p.Graphics)))
                {
                    profile.Graphics.Core = profile.Graphics.Memory = 0;
                }
            });
            _notifications.Post(NotificationSeverity.Warning, "Overclock taken back",
                $"The PC stopped while avgstef tested +{crashed.Core} MHz core and +{crashed.Memory} MHz memory. The card runs at its normal clocks again.");
        }

        if (!DemoMode.IsOn && _guard.WasLeftActive)
        {
            // The watchdog normally did this already; doing it twice is harmless.
            await Task.Run(_card.Reset);
            _guard.Clear();
        }

        _store.Changed += (_, _) => _dispatcher.Post(() => _ = FollowAsync());
        _boost.StateChanged += (_, _) => _ = FollowAsync();
        _loop = Task.Run(LoopAsync);
        if (config.ApplyAtStart || config.Active == PerformanceProfiles.Standard)
        {
            await UseAsync(config.Current);
        }
        else
        {
            _store.Update(c => c.Active = PerformanceProfiles.Standard);
        }
    }

    /// <summary>Asks for readings until the result is disposed.</summary>
    public IDisposable Watch()
    {
        Interlocked.Increment(ref _watchers);
        Wake();
        return new Watcher(this);
    }

    /// <summary>Chooses a profile for good.</summary>
    public void Choose(string id) => _store.Update(c => c.Active = id);

    /// <summary>The next profile in the list, for the shortcut.</summary>
    public string Next()
    {
        var config = _store.Current;
        var next = config.Profiles[(config.Profiles.FindIndex(p => p.Id == config.Active) + 1) % config.Profiles.Count];
        Choose(next.Id);
        return next.Name;
    }

    /// <summary>
    /// Tries clocks on the graphics card: sets them, keeps the card busy for a while and checks every result. They are
    /// kept only when everything was right; otherwise the old ones come back.
    /// </summary>
    public async Task<StressResult> TestAsync(GraphicsTuning tuning, TimeSpan duration, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        if (_testing)
        {
            return new StressResult(false, 0, 0, "A test is already running.");
        }

        _testing = true;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _end.Token);
        var tooHot = false;
        void Watch(object? sender, EventArgs e)
        {
            if (Latest.Graphics.Temperature >= HottestInTest)
            {
                tooHot = true;
                stop.Cancel();
            }
        }

        using var readings = this.Watch();
        Updated += Watch;
        try
        {
            if (tuning.IsOverclocked)
            {
                // Written before the clocks change, so a crash is recognised at the next start.
                _store.Update(c => c.Trial = tuning.Clone());
            }

            if (await ApplyGraphicsAsync(tuning) is { } error)
            {
                return new StressResult(false, 0, 0, error);
            }

            var result = await _stress.RunAsync(duration, progress, stop.Token);
            if (tooHot)
            {
                result = new StressResult(false, result.Mistakes, 0, $"Stopped at {HottestInTest:0} °C. Raise the fan speed or lower the power limit first.");
            }

            _logger.LogInformation("Tested {Power}% {Core}/{Memory} MHz: {Result}", tuning.Power, tuning.Core, tuning.Memory, result);
            if (result.Passed && tuning.IsOverclocked)
            {
                _store.Update(c => c.Proven.Add(tuning.Clone()));
            }

            return result;
        }
        finally
        {
            Updated -= Watch;
            _testing = false;
            if (_store.Current.Trial is not null)
            {
                _store.Update(c => c.Trial = null);
            }

            await FollowAsync(force: true);
        }
    }

    /// <summary>Installs or removes the driver for motherboard fans.</summary>
    public async Task<string?> ChangeDriverAsync(bool install)
    {
        await _work.WaitAsync();
        try
        {
            _fansOpen = false;
            _boardFans.Clear();
            var error = await _fans.ChangeDriverAsync(install);
            FanProblem = null;
            return error;
        }
        finally
        {
            _work.Release();
            Wake();
        }
    }

    public bool IsDriverInstalled => _fans.IsDriverInstalled;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _end.Cancel();
        try
        {
            Task.WhenAny(Task.WhenAll(_loop ?? Task.CompletedTask), Task.Delay(3000)).Wait();
            Task.Run(() =>
            {
                _card.Reset();
                _fans.Reset();
            }).Wait(5000);
            _guard.Clear();
        }
        catch (AggregateException ex)
        {
            _logger.LogError(ex, "The performance changes could not be taken back; the watchdog does it");
        }

        RestorePower();
    }

    /// <summary>Works out which profile should be in use and switches to it.</summary>
    private async Task FollowAsync(bool force = false)
    {
        if (_disposed || (_testing && !force))
        {
            return;
        }

        var config = _store.Current;
        var forGame = _boost.ActiveGame is { } game && config.Games.TryGetValue(game.Id, out var id) ? config.Find(id) : null;
        _gameProfile = forGame?.Id;
        await UseAsync(forGame ?? config.Current);
    }

    private async Task UseAsync(PerformanceProfile profile)
    {
        var config = _store.Current;
        _boardRules = config.Fans;
        var switched = !string.Equals(profile.Id, _profile.Id, StringComparison.OrdinalIgnoreCase);
        _profile = profile;
        var wanted = profile.Graphics.Clone();
        string? skipped = null;
        if (wanted.IsOverclocked && !config.IsProven(wanted))
        {
            wanted.Core = Math.Min(0, wanted.Core);
            wanted.Memory = Math.Min(0, wanted.Memory);
            skipped = "The clocks of this profile were not tested yet, so they are not used.";
        }

        Problem = await ApplyGraphicsAsync(wanted) ?? skipped;
        if (switched || _powerBefore is null)
        {
            UsePower(profile.Power);
        }

        UpdateGuard();
        Wake();
        _dispatcher.Post(() => ProfileChanged?.Invoke(this, EventArgs.Empty));
    }

    private async Task<string?> ApplyGraphicsAsync(GraphicsTuning tuning)
    {
        await _work.WaitAsync();
        try
        {
            return await Task.Run(() => _card.Apply(tuning));
        }
        finally
        {
            _work.Release();
        }
    }

    private void UsePower(PowerMode? mode)
    {
        if (mode is null)
        {
            RestorePower();
            return;
        }

        _powerBefore ??= _power.Read();
        if (_powerBefore is not null)
        {
            _power.Set(mode.Value);
        }
    }

    private void RestorePower()
    {
        if (_powerBefore is { } before)
        {
            _powerBefore = null;
            _power.Set(before);
        }
    }

    private bool ControlsFans => _profile.Fan.Mode != FanMode.Automatic || _boardRules.Values.Any(r => r.Setting.Mode != FanMode.Automatic);

    private void UpdateGuard()
    {
        if (DemoMode.IsOn)
        {
            return;
        }

        if (ControlsFans || !_profile.Graphics.IsDefault || _testing)
        {
            _guard.Activate();
        }
        else
        {
            _guard.Clear();
        }
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // It is awake already.
        }
    }

    /// <summary>Reads the hardware at once, for recordings.</summary>
    internal Task PumpAsync() => StepAsync(TimeSpan.FromSeconds(1), handOverOnly: false);

    private async Task LoopAsync()
    {
        var clock = Stopwatch.StartNew();
        var last = clock.Elapsed;
        try
        {
            while (!_end.IsCancellationRequested)
            {
                var needed = ControlsFans || Volatile.Read(ref _watchers) > 0;
                await _wake.WaitAsync(needed ? Interval : TimeSpan.FromMinutes(5), _end.Token);
                if (!ControlsFans && Volatile.Read(ref _watchers) == 0)
                {
                    await StepAsync(TimeSpan.Zero, handOverOnly: true);
                    continue;
                }

                var now = clock.Elapsed;
                await StepAsync(now - last, handOverOnly: false);
                last = now;
            }
        }
        catch (OperationCanceledException)
        {
            // avgstef closes; Dispose puts everything back.
        }
    }

    private async Task StepAsync(TimeSpan passed, bool handOverOnly)
    {
        await _work.WaitAsync(_end.Token);
        try
        {
            if (handOverOnly)
            {
                _card.SetFan(null);
                _fans.Reset();
                return;
            }

            var seconds = Math.Clamp(passed.TotalSeconds, 0.1, 5);
            var reading = _card.Read();
            var speed = _cardFan.Next(_profile.Fan, reading.Temperature, seconds);
            // Zero means standing still, which the card's own control does safely while it is cool.
            var wanted = speed is > 0 ? Math.Max(speed.Value, _card.Limits?.LowestFan ?? 0) : (double?)null;
            var error = _card.SetFan(wanted);
            if (error is not null && _profile.Fan.Mode != FanMode.Automatic)
            {
                Problem = error;
            }

            IReadOnlyList<FanReading> fans = [];
            if (_fans.IsDriverInstalled && (_fansOpen || Volatile.Read(ref _watchers) > 0 || _boardRules.Count > 0))
            {
                FanProblem = _fans.Open();
                _fansOpen = true;
                fans = _fans.Read();
                foreach (var fan in fans)
                {
                    if (!_boardRules.TryGetValue(fan.Id, out var rule))
                    {
                        _fans.Set(fan.Id, null);
                        continue;
                    }

                    if (!_boardFans.TryGetValue(fan.Id, out var governor))
                    {
                        _boardFans[fan.Id] = governor = new FanGovernor();
                    }

                    // The processor must never lose its fan, so motherboard fans always keep turning.
                    _fans.Set(fan.Id, governor.Next(rule.Setting, rule.Source == "gpu" ? reading.Temperature : _fans.ProcessorTemperature, seconds, FanGovernor.LowestTurning));
                }
            }

            var latest = new PerformanceReading(reading, _fans.ProcessorTemperature, fans, wanted);
            _dispatcher.Post(() =>
            {
                Latest = latest;
                Updated?.Invoke(this, EventArgs.Empty);
            });
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            _logger.LogWarning(ex, "Reading the hardware failed; the fans go back to their own control");
            _card.SetFan(null);
            _fans.Reset();
        }
        finally
        {
            _work.Release();
        }
    }

    private sealed class Watcher(PerformanceService owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                Interlocked.Decrement(ref owner._watchers);
                owner.Wake();
            }
        }
    }
}

/// <summary>
/// Makes sure fans and clocks never stay changed after a crash: a second, tiny avgstef waits for this one to end and
/// resets the hardware when it did not do so itself.
/// </summary>
public sealed class PerformanceGuard
{
    public const string Argument = "--performance-guard";

    private const double SafeSpeed = 75;

    private readonly string _marker;
    private readonly ILogger _logger;
    private Process? _process;

    public PerformanceGuard(IAppPaths paths, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _marker = Path.Combine(paths.ConfigurationDirectory, "performance.active");
        _logger = logger;
    }

    public bool WasLeftActive => File.Exists(_marker);

    public void Activate()
    {
        try
        {
            File.WriteAllText(_marker, string.Empty);
            if (_process is { HasExited: false } || Environment.ProcessPath is not { } path)
            {
                return;
            }

            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Argument);
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            start.ArgumentList.Add(_marker);
            _process = Process.Start(start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _logger.LogWarning(ex, "The performance watchdog did not start");
        }
    }

    public void Clear()
    {
        try
        {
            // The watchdog may stay: without this file it does nothing.
            File.Delete(_marker);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "The marker stays; the watchdog resets the hardware once more");
        }
    }

    /// <summary>The watchdog itself. Returns when there is nothing left to do.</summary>
    public static void Run(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var at = Array.IndexOf(arguments, Argument);
        if (at < 0 || arguments.Length < at + 3 || !int.TryParse(arguments[at + 1], out var id))
        {
            return;
        }

        try
        {
            using var owner = Process.GetProcessById(id);
            owner.WaitForExit();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // It is gone already.
        }

        if (File.Exists(arguments[at + 2]))
        {
            using (var card = new WindowsIntegration.Performance.WindowsGraphicsCard(Microsoft.Extensions.Logging.Abstractions.NullLogger<WindowsIntegration.Performance.WindowsGraphicsCard>.Instance))
            {
                card.ForceReset();
            }

            // The BIOS values are lost with the process that changed them. A safe, audible speed stays until the next restart.
            var fans = new WindowsIntegration.Performance.MotherboardFans(Microsoft.Extensions.Logging.Abstractions.NullLogger<WindowsIntegration.Performance.MotherboardFans>.Instance);
            if (fans.Open() is null)
            {
                foreach (var fan in fans.Read())
                {
                    fans.Set(fan.Id, SafeSpeed);
                }
            }

            File.Delete(arguments[at + 2]);
        }
    }
}
