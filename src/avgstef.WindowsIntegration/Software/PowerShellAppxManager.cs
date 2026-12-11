using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using avgstef.Core.Debloat;
using avgstef.Core.Software;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Software;

/// <summary>
/// Store app management through Windows PowerShell's Appx module (current user only). Scripts are fixed templates
/// sent with -EncodedCommand; the only variable parts are validated package names and quoted paths.
/// </summary>
public sealed partial class PowerShellAppxManager : IAppxManager
{
    private const string ListScript = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
        $items = @(Get-AppxPackage | ForEach-Object {
            [pscustomobject]@{
                Name            = $_.Name
                FullName        = $_.PackageFullName
                Publisher       = $_.Publisher
                Version         = [string]$_.Version
                InstallLocation = $_.InstallLocation
                IsFramework     = [bool]$_.IsFramework
                NonRemovable    = [bool]$_.NonRemovable
                SignatureKind   = [string]$_.SignatureKind
                Dependencies    = @($_.Dependencies | ForEach-Object { $_.PackageFullName })
            }
        })
        ConvertTo-Json -InputObject $items -Depth 3 -Compress
        """;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly IProcessRunner _runner;
    private readonly ILogger<PowerShellAppxManager> _logger;

    public PowerShellAppxManager(IProcessRunner runner, ILogger<PowerShellAppxManager> logger)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public static string PowerShellPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

    [GeneratedRegex(@"^[A-Za-z0-9._~\-]+$")]
    private static partial Regex PackageFullNamePattern();

    public async Task<IReadOnlyList<AppxPackageInfo>> GetInstalledAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(ListScript, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException("Windows did not list installed Store apps: " + FirstLine(result.Error));
        }

        return ParsePackages(result.Output);
    }

    public Task<ProcessResult> RemoveAsync(string packageFullName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packageFullName) || !PackageFullNamePattern().IsMatch(packageFullName))
        {
            throw new ArgumentException("Invalid package name.", nameof(packageFullName));
        }

        return RunAsync($"$ErrorActionPreference = 'Stop'\nRemove-AppxPackage -Package {Quote(packageFullName)}", cancellationToken);
    }

    public Task<ProcessResult> RegisterAsync(string manifestPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(manifestPath) || manifestPath.Any(char.IsControl)
            || !manifestPath.EndsWith("AppxManifest.xml", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Invalid manifest path.", nameof(manifestPath));
        }

        return RunAsync($"$ErrorActionPreference = 'Stop'\nAdd-AppxPackage -DisableDevelopmentMode -Register {Quote(manifestPath)}", cancellationToken);
    }

    public static IReadOnlyList<AppxPackageInfo> ParsePackages(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var start = json.IndexOf('[', StringComparison.Ordinal);
        var items = JsonSerializer.Deserialize<List<AppxDto>>(start > 0 ? json[start..] : json, JsonOptions) ?? [];
        return items
            .Where(i => !string.IsNullOrWhiteSpace(i.Name) && !string.IsNullOrWhiteSpace(i.FullName))
            .Select(i => new AppxPackageInfo(i.Name!, i.FullName!, i.Publisher, i.Version, i.InstallLocation, i.IsFramework, i.NonRemovable, i.SignatureKind,
                (IReadOnlyList<string>?)i.Dependencies?.Where(d => !string.IsNullOrWhiteSpace(d)).ToList() ?? []))
            .ToList();
    }

    /// <summary>PowerShell single-quoted literal: only the quote character needs escaping (by doubling).</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private async Task<ProcessResult> RunAsync(string script, CancellationToken cancellationToken)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        _logger.LogDebug("Running PowerShell Appx script ({Length} chars)", script.Length);
        return await _runner.RunAsync(PowerShellPath, ["-NoProfile", "-NonInteractive", "-EncodedCommand", encoded], null, cancellationToken).ConfigureAwait(false);
    }

    private static string FirstLine(string text)
        => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "unknown error";

    private sealed class AppxDto
    {
        public string? Name { get; set; }

        public string? FullName { get; set; }

        public string? Publisher { get; set; }

        public string? Version { get; set; }

        public string? InstallLocation { get; set; }

        public bool IsFramework { get; set; }

        public bool NonRemovable { get; set; }

        public string? SignatureKind { get; set; }

        public List<string>? Dependencies { get; set; }
    }
}
