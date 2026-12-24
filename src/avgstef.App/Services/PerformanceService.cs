using System.Diagnostics;
using System.Globalization;
using System.IO;
using avgstef.App.Demo;
using avgstef.Core.Configuration;
using avgstef.Core.Gaming;
using avgstef.Core.Notifications;
using avgstef.Core.Performance;
using avgstef.Core.Results;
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
public sealed class PerformanceService : IDisposable, IMatchPausable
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
    private readonly SemaphoreSlim _switching = new(1, 1);
    private Task? _loop;
    private PerformanceProfile _profile = PerformanceProfiles.Create(PerformanceProfiles.Standard);
    private Dictionary<string, ExtraFan> _boardRules = [];
    private PowerMode? _powerBefore;
    private string? _gameProfile;
    private GraphicsTuning _inUse = new();
    private bool _mustPutBack;
    private int _watchers;
    private volatile bool _fansOpen;
    private volatile bool _boardPaused;
    private bool _testing;
    private int _failures;
    private volatile bool _disposed;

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
                c.Withdraw(crashed);
            });
            _notifications.Post(NotificationSeverity.Warning, "Overclock taken back",
                $"The PC stopped while avgstef tested +{crashed.Core} MHz core and +{crashed.Memory} MHz memory. The card runs at its normal clocks again.");
        }

        if (!DemoMode.IsOn && _guard.ReadLeftover() is { } left)
        {
            await PutBackAsync(left, askAboutClocks: config.Trial is null);
        }

        if (config.Proven.Count > 0 && (await LimitsAsync())?.Name is { } card)
        {
            CheckCard(card);
        }

        config = _store.Current;

        _store.Changed += (_, _) => _dispatcher.Post(() => _ = FollowAsync());
        _boost.StateChanged += (_, _) => _ = FollowAsync();
        _loop = Task.Run(LoopAsync);
        if (config.ApplyAtStart || config.Active == PerformanceProfiles.Standard)
        {
            await FollowAsync();
        }
        else
        {
            _store.Update(c => c.Active = PerformanceProfiles.Standard);
        }
    }

    /// <summary>avgstef ended without putting the hardware back, and the watchdog did not do it either.</summary>
    private async Task PutBackAsync(PerformanceLeftover left, bool askAboutClocks)
    {
        var error = await Task.Run(_card.ForceReset);
        if (left.PowerBefore is { } mode)
        {
            // Unlike clocks, Windows keeps this over a restart.
            _power.Set(mode);
        }

        if (left.PcRestarted && !left.WindowsEnded && left.Clocks.IsFaster && askAboutClocks)
        {
            _logger.LogWarning("The PC stopped while {Core}/{Memory} MHz were in use", left.Clocks.Core, left.Clocks.Memory);
            _store.Update(c => c.Doubted = left.Clocks);
            _notifications.Post(NotificationSeverity.Warning, "Your PC stopped while it was overclocked",
                "This can be the overclock or something else, such as a power cut. The card runs at its normal clocks until you decide on the Performance page.");
        }

        // A restart of the PC resets the card by itself. Otherwise the mark stays until the reset has worked.
        if (error is null || left.PcRestarted)
        {
            _guard.Clear();
        }
        else
        {
            _mustPutBack = true;
            _notifications.Post(NotificationSeverity.Warning, "Fans or clocks may still be changed",
                "avgstef closed without putting them back, and Windows does not let it do that now. Restart avgstef as administrator, or restart the PC.");
        }
    }

    /// <summary>A pass on one graphics card says nothing about another.</summary>
    internal void CheckCard(string name)
    {
        var known = _store.Current.ProvenOn;
        if (string.Equals(known, name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _store.Update(c =>
        {
            c.ProvenOn = name;
            if (known is not null)
            {
                c.Proven.Clear();
            }
        });
        if (known is not null)
        {
            _notifications.Post(NotificationSeverity.Info, "New graphics card", "Overclocks were tested on another card, so they are tested again before avgstef uses them.");
        }
    }

    /// <summary>The user's answer after a crash: true uses the clocks again, false goes back to normal clocks for good.</summary>
    public void AnswerDoubt(bool useAgain) => _store.Update(c =>
    {
        if (c.Doubted is { } clocks)
        {
            c.Doubted = null;
            if (!useAgain)
            {
                c.Withdraw(clocks);
            }
        }
    });

    /// <summary>Windows is shutting down, so an end without goodbye is no crash.</summary>
    public void WindowsEnds() => _guard.WindowsEnds();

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

            if (!DemoMode.IsOn)
            {
                _guard.Activate(tuning, _powerBefore);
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
            if (tuning.IsOverclocked && result.Passed)
            {
                var card = (await LimitsAsync())?.Name;
                _store.Update(c =>
                {
                    c.Proven.Add(tuning.Clone());
                    c.ProvenOn = card ?? c.ProvenOn;
                    if (c.Doubted is { } doubted && doubted.Core <= tuning.Core && doubted.Memory <= tuning.Memory)
                    {
                        c.Doubted = null;
                    }
                });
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

    /// <summary>For a clean match the mainboard controls the case fans itself, and avgstef leaves the fan driver alone.</summary>
    public bool IsPaused
    {
        get => _boardPaused;
        set
        {
            _boardPaused = value;
            Wake();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _end.Cancel();
        var isClean = false;
        try
        {
            var reset = Task.Run(async () =>
            {
                // A reading or a change that is under way ends first; nothing new starts after this.
                await _work.WaitAsync(TimeSpan.FromSeconds(3));
                var card = _card.Reset();
                return card ?? _fans.Reset();
            });
            isClean = reset.Wait(TimeSpan.FromSeconds(8)) && reset.Result is null;
        }
        catch (AggregateException ex)
        {
            _logger.LogError(ex, "The performance changes could not be taken back");
        }

        isClean &= RestorePower();
        if (isClean && !_mustPutBack)
        {
            _guard.Clear();
        }
        else
        {
            _logger.LogWarning("Something is still changed; the watchdog or the next start puts it back");
        }
    }

    /// <summary>Works out which profile should be in use and switches to it.</summary>
    private async Task FollowAsync(bool force = false)
    {
        if (_disposed || (_testing && !force))
        {
            return;
        }

        // One switch after the other, and each looks again at what is wanted, so the last choice always wins.
        await _switching.WaitAsync();
        try
        {
            if (!_disposed && (!_testing || force))
            {
                await SwitchAsync();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogError(ex, "The profile could not be used");
            Problem = PlainError.Explain(ex);
        }
        finally
        {
            _switching.Release();
        }
    }

    private async Task SwitchAsync()
    {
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
        if (config.IsHeld(wanted) || (wanted.IsOverclocked && !config.IsProven(wanted)))
        {
            skipped = config.IsHeld(wanted) ? null : "The clocks of this profile were not tested yet, so they are not used.";
            wanted.Core = Math.Min(0, wanted.Core);
            wanted.Memory = Math.Min(0, wanted.Memory);
        }

        // The watchdog starts first: clocks that stop the PC at once must not go unnoticed.
        _inUse = wanted;
        if (!DemoMode.IsOn && (ControlsFans || !wanted.IsDefault))
        {
            _guard.Activate(wanted, _powerBefore);
        }

        var error = await ApplyGraphicsAsync(wanted);
        Problem = error ?? skipped;
        if (error is not null && await ResetCardAsync() is null)
        {
            // A refused profile can be in use by half, for example its power limit but not its clocks. Now nothing of it is.
            _inUse = new GraphicsTuning();
        }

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
            return await Task.Run(() => _disposed ? null : _card.Apply(tuning));
        }
        finally
        {
            _work.Release();
        }
    }

    private async Task<string?> ResetCardAsync()
    {
        await _work.WaitAsync();
        try
        {
            return await Task.Run(_card.Reset);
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

    private bool RestorePower()
    {
        if (_powerBefore is not { } before)
        {
            return true;
        }

        if (!_power.Set(before))
        {
            return false;
        }

        _powerBefore = null;
        return true;
    }

    private bool ControlsFans => _profile.Fan.Mode != FanMode.Automatic || _boardRules.Values.Any(r => r.Setting.Mode != FanMode.Automatic);

    private void UpdateGuard()
    {
        if (DemoMode.IsOn)
        {
            return;
        }

        if (ControlsFans || !_inUse.IsDefault || _testing || _powerBefore is not null)
        {
            _guard.Activate(_inUse, _powerBefore);
        }
        else if (!_mustPutBack)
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
            if (_boardPaused)
            {
                if (_fansOpen)
                {
                    // First give the fans back, then stay away from the driver.
                    LetGo(_fans.Reset);
                    _fansOpen = false;
                    FanProblem = "Paused for a clean match. The mainboard controls the fans now.";
                }
            }
            else if (_fans.IsDriverInstalled && (_fansOpen || Volatile.Read(ref _watchers) > 0 || _boardRules.Count > 0))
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

            _failures = 0;
            var latest = new PerformanceReading(reading, _boardPaused ? null : _fans.ProcessorTemperature, fans, wanted);
            _dispatcher.Post(() =>
            {
                Latest = latest;
                Updated?.Invoke(this, EventArgs.Empty);
            });
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            // This can go on every second, so only the first time and then once in ten minutes are worth a line.
            if (_failures++ % 600 == 0)
            {
                _logger.LogWarning(ex, "Reading the hardware failed {Count} time(s); the fans go back to their own control", _failures);
            }

            LetGo(() => _card.SetFan(null));
            LetGo(_fans.Reset);
        }
        finally
        {
            _work.Release();
        }
    }

    /// <summary>Gives fans back. The library that just failed is asked again here, and must not end the control loop.</summary>
    private void LetGo(Func<string?> giveBack)
    {
        try
        {
            giveBack();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "A fan did not answer");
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

/// <summary>What the last avgstef left behind when it ended without putting the hardware back.</summary>
/// <param name="Clocks">What the graphics card was set to.</param>
/// <param name="PcRestarted">The PC started again since then, which puts the card back by itself.</param>
/// <param name="WindowsEnded">Windows was shutting down normally.</param>
/// <param name="PowerBefore">The Windows power mode from before, when a profile had changed it.</param>
public sealed record PerformanceLeftover(GraphicsTuning Clocks, bool PcRestarted, bool WindowsEnded, PowerMode? PowerBefore = null);

/// <summary>
/// Makes sure fans and clocks never stay changed after a crash: a second, tiny avgstef waits for this one to end and
/// resets the hardware when it did not do so itself.
/// </summary>
public sealed class PerformanceGuard
{
    public const string Argument = "--performance-guard";

    private const double SafeSpeed = 75;
    private const string Ended = "ended";
    private const string PowerMark = "power=";

    private readonly string _marker;
    private readonly ILogger _logger;
    private Process? _process;

    public PerformanceGuard(IAppPaths paths, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _marker = Path.Combine(paths.ConfigurationDirectory, "performance.active");
        _logger = logger;
    }

    /// <summary>Null when the last avgstef (or its watchdog) put everything back.</summary>
    public PerformanceLeftover? ReadLeftover() => ReadLeftover(_marker, DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64));

    internal static PerformanceLeftover? ReadLeftover(string marker, DateTime started)
    {
        try
        {
            if (!File.Exists(marker))
            {
                return null;
            }

            var parts = ReadMark(marker).Split(';');
            var tuning = new GraphicsTuning();
            if (parts.Length >= 4 && Number(parts[1]) is { } power && Number(parts[2]) is { } core && Number(parts[3]) is { } memory)
            {
                tuning = new GraphicsTuning { Power = power, Core = core, Memory = memory };
                tuning.Normalize();
            }

            return new PerformanceLeftover(tuning, File.GetLastWriteTimeUtc(marker) < started, parts.Contains(Ended), PowerIn(parts));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PerformanceLeftover(new GraphicsTuning(), false, false);
        }
    }

    /// <summary>avgstef and its watchdog can use the file at the same moment, so neither may lock the other out.</summary>
    internal static string ReadMark(string marker)
    {
        using var stream = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static void WriteMark(string marker, string text)
    {
        using var stream = new FileStream(marker, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        using var writer = new StreamWriter(stream);
        writer.Write(text);
    }

    internal static string Describe(int owner, GraphicsTuning tuning, PowerMode? before = null)
        => string.Create(CultureInfo.InvariantCulture, $"{owner};{tuning.Power};{tuning.Core};{tuning.Memory}") + (before is { } mode ? $";{PowerMark}{mode}" : string.Empty);

    private static PowerMode? PowerIn(IEnumerable<string> parts)
        => parts.FirstOrDefault(p => p.StartsWith(PowerMark, StringComparison.Ordinal)) is { } part
            && Enum.TryParse<PowerMode>(part[PowerMark.Length..], out var mode) && Enum.IsDefined(mode) ? mode : null;

    private static int? Number(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    public void WindowsEnds()
    {
        try
        {
            if (File.Exists(_marker))
            {
                WriteMark(_marker, ReadMark(_marker) + ";" + Ended);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "The end of Windows could not be noted");
        }
    }

    public void Activate(GraphicsTuning tuning, PowerMode? before = null)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        try
        {
            WriteMark(_marker, Describe(Environment.ProcessId, tuning, before));
            if (_process is { HasExited: false } || Environment.ProcessPath is not { } path
                || !string.Equals(Path.GetFileNameWithoutExtension(path), "avgstef", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Argument);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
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

        // Another avgstef may be running by now, with its own watchdog.
        if (File.Exists(arguments[at + 2]) && ReadMark(arguments[at + 2]).Split(';') is var parts && (Number(parts[0]) ?? id) == id)
        {
            if (PowerIn(parts) is { } mode)
            {
                new WindowsIntegration.SystemInfo.WindowsPowerMode().Set(mode);
            }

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
