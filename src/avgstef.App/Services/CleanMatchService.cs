using avgstef.Core.Activity;
using avgstef.Core.Gaming;
using avgstef.Modules.Gaming;

namespace avgstef.App.Services;

/// <summary>
/// Switches off what avgstef itself draws or drives while a match with a strict anti-cheat runs: overlay, crosshair and the
/// fan driver. It only pauses them, so everything is back after the match, and also after a crash of avgstef.
/// </summary>
public sealed class CleanMatchService
{
    private readonly IReadOnlyList<IMatchPausable> _parts;
    private readonly GameBoostService _boost;
    private readonly GamingConfigStore _config;
    private readonly IActivityLog _activity;
    private string? _game;
    private bool _byHand;

    public CleanMatchService(IEnumerable<IMatchPausable> parts, GameBoostService boost, GamingConfigStore config, IActivityLog activity)
    {
        _parts = (parts ?? throw new ArgumentNullException(nameof(parts))).ToList();
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _activity = activity ?? throw new ArgumentNullException(nameof(activity));
    }

    public event EventHandler? Changed;

    public bool IsOn { get; private set; }

    public void Start()
    {
        _boost.StateChanged += (_, _) => Follow();
        _config.Changed += (_, _) => Follow();
        Follow();
    }

    /// <summary>Switched on by hand, it ends with the next match; switched off by hand, it stays off for the running one.</summary>
    public void Toggle()
    {
        _byHand = !IsOn;
        _game = _boost.ActiveGame?.Id;
        Set(!IsOn);
    }

    internal void Follow()
    {
        var game = _boost.ActiveGame?.Id;
        if (game == _game && game is not null)
        {
            return;
        }

        if (game is not null)
        {
            // A game started.
            _game = game;
            Set(IsOn || _config.Current.CleanGames.Contains(game, StringComparer.OrdinalIgnoreCase));
        }
        else if (_game is not null)
        {
            // The match is over.
            _game = null;
            _byHand = false;
            Set(false);
        }
        else if (IsOn && !_byHand)
        {
            Set(false);
        }
    }

    private void Set(bool on)
    {
        if (on == IsOn)
        {
            return;
        }

        IsOn = on;
        foreach (var part in _parts)
        {
            part.IsPaused = on;
        }

        _activity.Record(ActivitySeverity.Info, on ? "Clean match on" : "Clean match off", on ? "Overlay, crosshair and case fan control are paused." : "Overlay, crosshair and case fan control are back.");
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
