using System.Security;
using avgstef.Core.Gaming;
using avgstef.Core.Optimization;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Gaming;

/// <summary>
/// Per-game options stored exactly where Windows keeps them, so they also show in Windows' own Settings and the
/// program's Properties › Compatibility tab:
/// GPU preference (HKCU DirectX\UserGpuPreferences), fullscreen optimizations and DPI override (HKCU AppCompatFlags\Layers)
/// and start-up CPU priority (HKLM Image File Execution Options\name.exe\PerfOptions, administrator only).
/// Options set back to default are removed; values written by Windows or other tools are kept.
/// </summary>
public sealed class GameSettingsService : IGameSettingsStore
{
    internal const string GpuKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    internal const string GlobalGpuValue = "DirectXUserGlobalSettings";
    internal const string LayersKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    internal const string IfeoKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    private readonly IRegistryAccess _registry;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<GameSettingsService> _logger;

    public GameSettingsService(IRegistryAccess registry, ISystemInfoProvider systemInfo, ILogger<GameSettingsService> logger)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public GameSettings Read(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        try
        {
            var gpu = GameSettingsFormat.ParseGpu(ReadString(RegistryHive.CurrentUser, GpuKey, executablePath));
            var layers = ReadString(RegistryHive.CurrentUser, LayersKey, executablePath);
            var priority = GameSettingsFormat.ParsePriority(_registry.Read(RegistryHive.LocalMachine, PerfKey(executablePath), "CpuPriorityClass").Value);
            return new GameSettings(gpu, GameSettingsFormat.HasFullscreenOptimizationsDisabled(layers), GameSettingsFormat.ParseDpi(layers), priority);
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            _logger.LogWarning(ex, "Could not read game settings for {Exe}", executablePath);
            return GameSettings.Default;
        }
    }

    public GameSettingsResult Write(string executablePath, GameSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentNullException.ThrowIfNull(settings);
        if (!executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(executablePath))
        {
            return new GameSettingsResult(false, "Per-game settings need the full path of the game's .exe.");
        }

        var current = Read(executablePath);
        var notes = new List<string>();
        try
        {
            if (current.Gpu != settings.Gpu)
            {
                var existing = ReadString(RegistryHive.CurrentUser, GpuKey, executablePath);
                var value = GameSettingsFormat.SetPair(existing, "GpuPreference", settings.Gpu == GpuPreference.Default ? null : ((int)settings.Gpu).ToString(System.Globalization.CultureInfo.InvariantCulture));
                SetOrDelete(RegistryHive.CurrentUser, GpuKey, executablePath, value);
            }

            if (current.DisableFullscreenOptimizations != settings.DisableFullscreenOptimizations || current.Dpi != settings.Dpi)
            {
                var existing = ReadString(RegistryHive.CurrentUser, LayersKey, executablePath);
                SetOrDelete(RegistryHive.CurrentUser, LayersKey, executablePath, GameSettingsFormat.BuildLayers(existing, settings.DisableFullscreenOptimizations, settings.Dpi));
            }

            if (current.Priority != settings.Priority)
            {
                if (!_systemInfo.IsProcessElevated())
                {
                    notes.Add("CPU priority needs avgstef to run as administrator, so it was not changed");
                }
                else if (GameSettingsFormat.PriorityClass(settings.Priority) is { } priorityClass)
                {
                    _registry.Write(RegistryHive.LocalMachine, PerfKey(executablePath), "CpuPriorityClass", RegistryValueType.DWord, priorityClass);
                }
                else
                {
                    RemovePriority(executablePath);
                }
            }
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            _logger.LogError(ex, "Writing game settings for {Exe} failed", executablePath);
            return new GameSettingsResult(false, $"Windows refused the change ({ex.Message}).");
        }

        var saved = Read(executablePath);
        var verified = saved.Gpu == settings.Gpu && saved.DisableFullscreenOptimizations == settings.DisableFullscreenOptimizations
                       && saved.Dpi == settings.Dpi && (saved.Priority == settings.Priority || notes.Count > 0);
        if (!verified)
        {
            return new GameSettingsResult(false, "The settings could not be confirmed after saving; a policy may control them.");
        }

        _logger.LogInformation("Saved game settings for {Exe}: {Settings}", executablePath, settings);
        var message = "Saved. Changes apply the next time the game starts.";
        return new GameSettingsResult(true, notes.Count == 0 ? message : $"{message} {string.Join(". ", notes)}.");
    }

    public GlobalGraphicsSettings ReadGlobal()
    {
        try
        {
            var text = ReadString(RegistryHive.CurrentUser, GpuKey, GlobalGpuValue);
            return new GlobalGraphicsSettings(
                GameSettingsFormat.GetPair(text, "SwapEffectUpgradeEnable") == "1",
                GameSettingsFormat.GetPair(text, "VRROptimizeEnable") == "1");
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            _logger.LogWarning(ex, "Could not read the global graphics settings");
            return new GlobalGraphicsSettings(false, false);
        }
    }

    public GameSettingsResult WriteGlobal(GlobalGraphicsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            var text = ReadString(RegistryHive.CurrentUser, GpuKey, GlobalGpuValue);
            text = GameSettingsFormat.SetPair(text, "SwapEffectUpgradeEnable", settings.WindowedOptimizations ? "1" : "0");
            text = GameSettingsFormat.SetPair(text, "VRROptimizeEnable", settings.VariableRefreshRate ? "1" : "0");
            SetOrDelete(RegistryHive.CurrentUser, GpuKey, GlobalGpuValue, text);
        }
        catch (Exception ex) when (IsRegistryError(ex))
        {
            return new GameSettingsResult(false, $"Windows refused the change ({ex.Message}).");
        }

        return ReadGlobal() == settings
            ? new GameSettingsResult(true, "Saved. Games pick this up the next time they start.")
            : new GameSettingsResult(false, "The setting could not be confirmed after saving.");
    }

    private void RemovePriority(string executablePath)
    {
        var key = PerfKey(executablePath);
        _registry.DeleteValue(RegistryHive.LocalMachine, key, "CpuPriorityClass");
    }

    /// <summary>Image File Execution Options are keyed by file name only.</summary>
    internal static string PerfKey(string executablePath) => $@"{IfeoKey}\{Path.GetFileName(executablePath)}\PerfOptions";

    private void SetOrDelete(RegistryHive hive, string key, string name, string? value)
    {
        if (value is null)
        {
            _registry.DeleteValue(hive, key, name);
        }
        else
        {
            _registry.Write(hive, key, name, RegistryValueType.String, value);
        }
    }

    private string? ReadString(RegistryHive hive, string key, string name) => _registry.Read(hive, key, name).Value as string;

    private static bool IsRegistryError(Exception ex) => ex is UnauthorizedAccessException or SecurityException or IOException;
}
