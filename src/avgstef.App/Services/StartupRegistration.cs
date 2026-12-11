using System.IO;
using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace avgstef.App.Services;

/// <summary>Starts avgstef when you sign in, through your own (per-user) Run key. No administrator rights are needed.</summary>
public interface IStartupRegistration
{
    /// <summary>The command-line switch Windows passes when it starts avgstef at sign-in.</summary>
    const string AutostartArgument = "--autostart";

    bool IsSupported { get; }

    /// <summary>Adds, updates or removes avgstef's Run entry so it matches <paramref name="enabled"/>.</summary>
    void Sync(bool enabled);
}

public sealed class StartupRegistration : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "avgstef";

    private readonly ILogger<StartupRegistration> _logger;

    public StartupRegistration(ILogger<StartupRegistration> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Only a published avgstef.exe can be registered (not "dotnet avgstef.dll" during development).</summary>
    public bool IsSupported => ExecutablePath is not null;

    private static string? ExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;
            return path is not null && !string.Equals(Path.GetFileNameWithoutExtension(path), "dotnet", StringComparison.OrdinalIgnoreCase) ? path : null;
        }
    }

    public void Sync(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            var existing = key.GetValue(ValueName) as string;
            if (!enabled || ExecutablePath is not { } exe)
            {
                if (existing is not null)
                {
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
                    _logger.LogInformation("Removed avgstef from startup");
                }

                return;
            }

            var command = $"\"{exe}\" {IStartupRegistration.AutostartArgument}";
            if (!string.Equals(existing, command, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(ValueName, command, RegistryValueKind.String);
                _logger.LogInformation("avgstef will start with Windows: {Command}", command);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            _logger.LogWarning(ex, "Could not update the startup entry");
        }
    }
}
