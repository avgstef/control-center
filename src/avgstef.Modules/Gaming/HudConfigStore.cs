using avgstef.Core.Configuration;
using avgstef.Core.Hud;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Gaming;

/// <summary>Overlay and widget choices in <c>%LOCALAPPDATA%\avgstef\hud.json</c>.</summary>
public sealed class HudConfigStore
{
    private readonly string _path;
    private readonly ILogger<HudConfigStore> _logger;
    private readonly object _gate = new();
    private HudConfig? _current;

    public HudConfigStore(IAppPaths paths, ILogger<HudConfigStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.ConfigurationDirectory, "hud.json");
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler? Changed;

    /// <summary>A copy of the current choices.</summary>
    public HudConfig Current
    {
        get
        {
            lock (_gate)
            {
                return Load().Clone();
            }
        }
    }

    /// <summary>Changes the choices and saves them. The change is kept for this run even when the file cannot be written.</summary>
    public void Update(Action<HudConfig> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            var copy = Load().Clone();
            change(copy);
            copy.Normalize();
            _current = copy;
            try
            {
                JsonFile.Write(_path, copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Could not save the overlay and widget choices");
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private HudConfig Load()
    {
        if (_current is null)
        {
            _current = JsonFile.Read<HudConfig>(_path, _logger) ?? new HudConfig();
            _current.Normalize();
        }

        return _current;
    }
}
