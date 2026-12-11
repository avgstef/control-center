namespace avgstef.Core.Configuration;

/// <summary>Well-known avgstef storage locations.</summary>
public interface IAppPaths
{
    /// <summary><c>%LOCALAPPDATA%\avgstef</c>: settings and machine-specific configuration.</summary>
    string ConfigurationDirectory { get; }

    /// <summary><c>%APPDATA%\avgstef</c>: profiles, history and other roaming user data (used from Phase 2 onward).</summary>
    string ApplicationDataDirectory { get; }

    /// <summary><c>%LOCALAPPDATA%\avgstef\logs</c>.</summary>
    string LogDirectory { get; }

    string SettingsFilePath { get; }

    /// <summary><c>%LOCALAPPDATA%\avgstef\cache</c>: downloaded app icons and other re-creatable data.</summary>
    string CacheDirectory => Path.Combine(ConfigurationDirectory, "cache");

    /// <summary><c>%APPDATA%\avgstef\backups</c>: registry, driver and configuration backups.</summary>
    string BackupDirectory => Path.Combine(ApplicationDataDirectory, "backups");

    void EnsureDirectoriesExist();
}
