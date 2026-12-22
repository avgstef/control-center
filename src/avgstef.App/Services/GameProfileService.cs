using avgstef.Core.Gaming;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Switches the main display to the refresh rate chosen for a game when it starts, and back when it closes. The change
/// is never saved in Windows, so a restart also brings the normal rate back.
/// </summary>
public sealed class GameProfileService : IDisposable
{
    private readonly GameBoostService _boost;
    private readonly GamingConfigStore _config;
    private readonly IDisplayService _displays;
    private readonly ILogger<GameProfileService> _logger;
    private (string Device, int Rate)? _before;
    private string? _activeId;

    public GameProfileService(GameBoostService boost, GamingConfigStore config, IDisplayService displays, ILogger<GameProfileService> logger)
    {
        _boost = boost ?? throw new ArgumentNullException(nameof(boost));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _displays = displays ?? throw new ArgumentNullException(nameof(displays));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public void Start() => _boost.StateChanged += (_, _) => Follow();

    public void Dispose() => Restore();

    internal void Follow()
    {
        var id = _boost.ActiveGame?.Id;
        if (string.Equals(id, _activeId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _activeId = id;
        Restore();
        if (id is null || !_config.Current.RefreshRates.TryGetValue(id, out var rate))
        {
            return;
        }

        var display = _displays.List().FirstOrDefault(d => d.IsPrimary);
        if (display is null || display.CurrentRefreshRate == rate || !display.AvailableRefreshRates.Contains(rate))
        {
            return;
        }

        var result = _displays.SetTemporaryRefreshRate(display.DeviceName, rate);
        _logger.LogInformation("Refresh rate for {Game}: {Message}", id, result.Message);
        if (result.Succeeded)
        {
            _before = (display.DeviceName, display.CurrentRefreshRate);
        }
    }

    private void Restore()
    {
        if (_before is { } before)
        {
            _before = null;
            _displays.SetTemporaryRefreshRate(before.Device, before.Rate);
        }
    }
}
