using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using avgstef.Core.Results;
using avgstef.WindowsIntegration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace avgstef.App.Services;

/// <summary>
/// Starts avgstef when you sign in: through your own (per-user) Run key without administrator rights, or through a
/// scheduled task with them, which fans, power and clocks need.
/// </summary>
public interface IStartupRegistration
{
    /// <summary>The command-line switch Windows passes when it starts avgstef at sign-in.</summary>
    const string AutostartArgument = "--autostart";

    bool IsSupported { get; }

    /// <summary>True when this avgstef lies where no other program can swap it, so Windows may start it with administrator rights.</summary>
    bool CanStartElevated { get; }

    /// <summary>True when Windows starts this avgstef with administrator rights at sign-in.</summary>
    bool StartsElevated { get; }

    /// <summary>Adds, updates or removes avgstef's Run entry so it matches <paramref name="enabled"/>. Never asks for rights.</summary>
    void Sync(bool enabled);

    /// <summary>Turns the start with administrator rights on or off. Windows asks for permission when avgstef does not have it.</summary>
    Task<OperationResult> SetElevatedAsync(bool on);
}

public sealed class StartupRegistration : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "avgstef";
    private const int Cancelled = 1223;

    private readonly ILogger<StartupRegistration> _logger;

    public StartupRegistration(ILogger<StartupRegistration> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Only a published avgstef.exe can be registered (not "dotnet avgstef.dll" during development).</summary>
    public bool IsSupported => ExecutablePath is not null;

    public bool CanStartElevated => ElevatedStartTask.IsProtected(ExecutablePath) && ElevatedStartTask.KeepsLibraries(ExecutablePath);

    public bool StartsElevated
    {
        get
        {
            try
            {
                return ExecutablePath is { } exe && ElevatedStartTask.IsOn(exe);
            }
            catch (Exception ex) when (ElevatedStartTask.IsTaskError(ex))
            {
                _logger.LogWarning(ex, "The start task could not be read");
                return false;
            }
        }
    }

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

            // With the task, the Run entry would start avgstef a second time.
            if (!enabled || ExecutablePath is not { } exe || StartsElevated)
            {
                if (existing is not null)
                {
                    key.DeleteValue(ValueName, throwOnMissingValue: false);
                    _logger.LogInformation("Removed avgstef's Run entry");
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

    public async Task<OperationResult> SetElevatedAsync(bool on)
    {
        if (ExecutablePath is not { } exe || (on && !CanStartElevated))
        {
            return OperationResult.Failure("avgstef has to be installed for all users first.");
        }

        try
        {
            string[] arguments = [ElevatedStartTask.Argument, on ? "on" : "off", ElevatedStartTask.CurrentUser];
            if (Environment.IsPrivilegedProcess)
            {
                await Task.Run(() => Change(arguments));
            }
            else
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
                foreach (var argument in arguments)
                {
                    start.ArgumentList.Add(argument);
                }

                using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows did not start avgstef.");
                await process.WaitForExitAsync();
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Cancelled)
        {
            return OperationResult.Failure("Nothing was changed, because Windows was not given permission.");
        }
        catch (Exception ex) when (ex is Win32Exception || ElevatedStartTask.IsTaskError(ex))
        {
            _logger.LogError(ex, "The start task could not be changed");
            return OperationResult.Failure($"Windows refused the change ({PlainError.Explain(ex)}).", ex);
        }

        // Only what Windows really has now counts.
        return StartsElevated == on
            ? OperationResult.Success(on ? "avgstef starts with Windows and brings your fans and clocks back." : "avgstef no longer starts with administrator rights.")
            : OperationResult.Failure("Windows did not keep the change.");
    }

    /// <summary>The part that runs with administrator rights, in this process or in a second one that ends at once.</summary>
    public static void Change(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var at = Array.IndexOf(arguments, ElevatedStartTask.Argument);
        var on = at >= 0 && arguments.Length > at + 1 && arguments[at + 1] == "on";
        var user = arguments.Length > at + 2 ? arguments[at + 2] : null;
        if (on)
        {
            ElevatedStartTask.TurnOn(
                ExecutablePath ?? throw new InvalidOperationException("avgstef could not find its own program."),
                user ?? throw new ArgumentException("The user is missing."),
                IStartupRegistration.AutostartArgument);
        }
        else
        {
            ElevatedStartTask.TurnOff(user);
        }
    }
}
