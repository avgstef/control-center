using avgstef.Core.Configuration;

namespace avgstef.Infrastructure.Configuration;

public sealed class AppPaths : IAppPaths
{
    public const string ProductFolderName = "avgstef";
    public const string SettingsFileName = "settings.json";

    /// <summary>Uses the standard locations: <c>%LOCALAPPDATA%\avgstef</c> and <c>%APPDATA%\avgstef</c>.</summary>
    public AppPaths()
        : this(
            Path.Combine(RequireFolder(Environment.SpecialFolder.LocalApplicationData), ProductFolderName),
            Path.Combine(RequireFolder(Environment.SpecialFolder.ApplicationData), ProductFolderName))
    {
    }

    public AppPaths(string configurationDirectory, string applicationDataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDataDirectory);

        ConfigurationDirectory = Path.GetFullPath(configurationDirectory);
        ApplicationDataDirectory = Path.GetFullPath(applicationDataDirectory);
        LogDirectory = Path.Combine(ConfigurationDirectory, "logs");
        SettingsFilePath = Path.Combine(ConfigurationDirectory, SettingsFileName);
    }

    public string ConfigurationDirectory { get; }

    public string ApplicationDataDirectory { get; }

    public string LogDirectory { get; }

    public string SettingsFilePath { get; }

    /// <summary>Creates an isolated layout under one root folder (tests and portable use).</summary>
    public static AppPaths ForRoot(string root)
        => new(Path.Combine(root, "config"), Path.Combine(root, "data"));

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(ConfigurationDirectory);
        Directory.CreateDirectory(ApplicationDataDirectory);
        Directory.CreateDirectory(LogDirectory);
    }

    private static string RequireFolder(Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException($"Windows did not provide the {folder} folder for this user.");
        }

        return path;
    }
}
