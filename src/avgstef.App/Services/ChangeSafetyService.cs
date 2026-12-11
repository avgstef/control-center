using avgstef.Core.Configuration;
using avgstef.Core.Recovery;
using avgstef.Core.SystemInfo;

namespace avgstef.App.Services;

/// <summary>
/// Runs before avgstef changes the system: creates a Windows restore point when the user allows it and avgstef has
/// administrator rights. Returns a sentence describing what happened, or null when the option is off.
/// </summary>
public sealed class ChangeSafetyService
{
    private readonly IRestorePointService _restorePoints;
    private readonly ISettingsService _settings;
    private readonly ISystemInfoProvider _systemInfo;

    public ChangeSafetyService(IRestorePointService restorePoints, ISettingsService settings, ISystemInfoProvider systemInfo)
    {
        _restorePoints = restorePoints ?? throw new ArgumentNullException(nameof(restorePoints));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
    }

    public async Task<string?> BeforeChangeAsync(string description)
    {
        if (!_settings.Current.CreateRestorePointBeforeChanges)
        {
            return null;
        }

        if (!_systemInfo.IsProcessElevated())
        {
            return "No restore point was created: that needs administrator rights. Your changes can still be undone in avgstef.";
        }

        var result = await _restorePoints.CreateAsync(description);
        return result.Message;
    }
}
