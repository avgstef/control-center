using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using avgstef.Core.Software;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Software;

/// <summary>Runs a process with redirected output and kills the whole process tree when cancelled.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, Action<string>? onOutputLine, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            // Byte for byte; every line is decoded by itself, see ToolText.
            StandardOutputEncoding = Encoding.Latin1,
            StandardErrorEncoding = Encoding.Latin1,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        var output = new StringBuilder();
        var error = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                return;
            }

            var line = ToolText.Decode(e.Data);
            lock (output)
            {
                output.AppendLine(line);
            }

            onOutputLine?.Invoke(line);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (error)
                {
                    error.AppendLine(ToolText.Decode(e.Data));
                }
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
            {
                // It ended already, or it (or an installer it started) has more rights than avgstef and goes on by itself.
            }

            throw;
        }

        // Flush the asynchronous output readers.
        process.WaitForExit();
        lock (output)
        {
            lock (error)
            {
                return new ProcessResult(process.ExitCode, output.ToString(), error.ToString());
            }
        }
    }
}

/// <summary>
/// WinGet through its command line. Every call passes arguments individually, accepts source agreements
/// (required for non-interactive use) and disables interactive prompts. Package agreements are accepted only for
/// installs and updates the user has confirmed in avgstef.
/// </summary>
public sealed class WinGetClient : IWinGetClient
{
    private static readonly string[] CommonArguments = ["--accept-source-agreements", "--disable-interactivity"];

    private readonly IProcessRunner _runner;
    private readonly Func<string?> _locate;
    private readonly ILogger<WinGetClient> _logger;

    /// <param name="locate">The full path of winget.exe, or null when it is not installed.</param>
    public WinGetClient(IProcessRunner runner, Func<string?> locate, ILogger<WinGetClient> logger)
    {
        _locate = locate ?? throw new ArgumentNullException(nameof(locate));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<string?> GetVersionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _runner.RunAsync(Locate(), ["--version"], null, cancellationToken).ConfigureAwait(false);
            var version = result.Output.Trim();
            return result.ExitCode == 0 && version.Length > 0 ? version : null;
        }
        catch (Win32Exception ex)
        {
            _logger.LogInformation(ex, "WinGet is not available");
            return null;
        }
    }

    public async Task<IReadOnlyList<WinGetPackage>> SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 200 || query.Any(char.IsControl))
        {
            throw new ArgumentException("Enter a search term of up to 200 characters.", nameof(query));
        }

        var result = await RunAsync(["search", "--query", query.Trim(), "--count", "60", .. CommonArguments], null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == WinGetErrors.NoApplicationsFound)
        {
            return [];
        }

        ThrowIfFailed(result, "search");
        return WinGetTableParser.ParseSearch(result.Output);
    }

    public async Task<IReadOnlyList<WinGetPackage>> ListInstalledAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["list", .. CommonArguments], null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == WinGetErrors.NoApplicationsFound)
        {
            return [];
        }

        ThrowIfFailed(result, "list installed software");
        return WinGetTableParser.ParseList(result.Output);
    }

    public async Task<IReadOnlyList<WinGetPackage>> ListUpgradesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["upgrade", .. CommonArguments], null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode is WinGetErrors.NoApplicationsFound or WinGetErrors.UpdateNotApplicable)
        {
            return [];
        }

        ThrowIfFailed(result, "check for updates");
        return WinGetTableParser.ParseUpgrades(result.Output);
    }

    public async Task<bool?> IsInstalledAsync(string packageId, CancellationToken cancellationToken = default)
    {
        ValidateId(packageId);
        try
        {
            var result = await RunAsync(["list", "--id", packageId, "--exact", .. CommonArguments], null, cancellationToken).ConfigureAwait(false);
            return result.ExitCode switch
            {
                0 => WinGetTableParser.ParseList(result.Output).Any(p => string.Equals(p.Id, packageId, StringComparison.OrdinalIgnoreCase)),
                WinGetErrors.NoApplicationsFound => false,
                _ => null,
            };
        }
        catch (WinGetException ex)
        {
            _logger.LogWarning(ex, "Could not verify whether {PackageId} is installed", packageId);
            return null;
        }
    }

    public async Task<WinGetCommandResult> RunOperationAsync(SoftwareOperationKind kind, WinGetPackage package, IProgress<string>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        ValidateId(package.Id);

        var arguments = BuildOperationArguments(kind, package);
        _logger.LogInformation("Running winget {WinGetArguments}", string.Join(' ', arguments));

        var result = await RunAsync(arguments, line =>
        {
            if (WinGetTableParser.ProgressLine(line) is { } text)
            {
                progress?.Report(text);
            }
        }, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("winget {Verb} {PackageId} exited with {ExitCode}", arguments[0], package.Id, result.ExitCode);
        return new WinGetCommandResult(result.ExitCode, result.Output);
    }

    public static IReadOnlyList<string> BuildOperationArguments(SoftwareOperationKind kind, WinGetPackage package)
    {
        var verb = kind switch
        {
            SoftwareOperationKind.Install => "install",
            SoftwareOperationKind.Uninstall => "uninstall",
            SoftwareOperationKind.Upgrade => "upgrade",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var arguments = new List<string> { verb, "--id", package.Id, "--exact", "--silent" };
        if (kind != SoftwareOperationKind.Uninstall)
        {
            arguments.Add("--accept-package-agreements");
            if (package.IsFromRepository)
            {
                arguments.Add("--source");
                arguments.Add(package.Source!);
            }
        }

        arguments.AddRange(CommonArguments);
        return arguments;
    }

    private async Task<ProcessResult> RunAsync(IReadOnlyList<string> arguments, Action<string>? onLine, CancellationToken cancellationToken)
    {
        try
        {
            return await _runner.RunAsync(Locate(), arguments, onLine, cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception ex)
        {
            throw new WinGetException("WinGet is not installed. Install or update “App Installer” from the Microsoft Store.", null, ex);
        }
    }

    /// <exception cref="Win32Exception">WinGet is not installed.</exception>
    private string Locate() => _locate() ?? throw new Win32Exception(2);

    private static void ThrowIfFailed(ProcessResult result, string action)
    {
        if (result.ExitCode != 0)
        {
            throw new WinGetException($"WinGet could not {action}: {WinGetErrors.Describe(result.ExitCode)}", result.ExitCode);
        }
    }

    private static void ValidateId(string packageId)
    {
        if (string.IsNullOrWhiteSpace(packageId) || packageId.Length > 512 || packageId.Any(char.IsControl))
        {
            throw new ArgumentException("Invalid package id.", nameof(packageId));
        }
    }
}
