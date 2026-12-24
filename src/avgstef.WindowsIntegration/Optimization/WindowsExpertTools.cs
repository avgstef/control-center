using avgstef.Core.Formatting;
using System.ComponentModel;
using System.Globalization;
using System.Security;
using System.Security.Cryptography;
using avgstef.Core.Configuration;
using avgstef.Core.Optimization;
using avgstef.Core.Software;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Win32Hive = Microsoft.Win32.RegistryHive;

namespace avgstef.WindowsIntegration.Optimization;

/// <summary>One-time expert actions, run with Windows' own tools from System32 with fixed arguments.</summary>
public sealed class WindowsExpertTools : IExpertToolRunner
{
    internal const string IfeoKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    /// <summary>Only administrators can write here, so a fingerprint in it proves that a backup file is the one avgstef wrote.</summary>
    internal const string FingerprintKey = @"SOFTWARE\avgstef\Backups";
    private const string EdgeDownload = "https://www.microsoft.com/edge/download";

    // Stock plans removed by "Remove the stock power plans": Power saver, Balanced, High performance.
    private static readonly string[] StockPlans = ["a1841308-3541-4fab-bc81-f71556f20b4a", "381b4222-f694-41f0-9685-ff5bb260df2e", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"];

    private readonly IProcessRunner _runner;
    private readonly IAppPaths _paths;
    private readonly IShellLauncher _shell;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly ILogger<WindowsExpertTools> _logger;

    public WindowsExpertTools(IProcessRunner runner, IAppPaths paths, IShellLauncher shell, ISystemInfoProvider systemInfo, ILogger<WindowsExpertTools> logger)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<ExpertTool> Tools { get; } = ExpertToolCatalog.All;

    public async Task<TweakResult> RunAsync(string toolId, CancellationToken cancellationToken = default)
    {
        var tool = Tools.FirstOrDefault(t => t.Id == toolId);
        if (tool is null)
        {
            return new TweakResult(false, "Unknown action.");
        }

        if (tool.RequiresAdministrator && !_systemInfo.IsProcessElevated())
        {
            return new TweakResult(false, $"{tool.Name} needs avgstef to run as administrator.");
        }

        try
        {
            var result = toolId switch
            {
                "net.flush-dns" => await SimpleAsync("ipconfig.exe", ["/flushdns"], "The DNS cache was cleared.", cancellationToken).ConfigureAwait(false),
                "net.reset-winsock" => await SimpleAsync("netsh.exe", ["winsock", "reset"], "Winsock was reset. Restart Windows to finish (avgstef never restarts for you).", cancellationToken).ConfigureAwait(false),
                "power.restore-default-plans" => await SimpleAsync("powercfg.exe", ["-restoredefaultschemes"], "Windows' default power plans are back and set to their defaults.", cancellationToken).ConfigureAwait(false),
                "power.remove-stock-plans" => await RemoveStockPlansAsync(cancellationToken).ConfigureAwait(false),
                "ifeo.clear" => await ClearIfeoAsync(cancellationToken).ConfigureAwait(false),
                "ifeo.restore" => await RestoreIfeoAsync(cancellationToken).ConfigureAwait(false),
                "edge.uninstall" => await UninstallEdgeAsync(cancellationToken).ConfigureAwait(false),
                "edge.reinstall" => OpenEdgeDownload(),
                _ => new TweakResult(false, "Unknown action."),
            };
            _logger.Log(result.Succeeded ? LogLevel.Information : LogLevel.Warning, "Expert action {Tool}: {Message}", toolId, result.Message);
            return result;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
        {
            _logger.LogError(ex, "Expert action {Tool} failed", toolId);
            return new TweakResult(false, $"{tool.Name} failed: {ex.Message}");
        }
    }

    private async Task<TweakResult> SimpleAsync(string tool, IReadOnlyList<string> arguments, string success, CancellationToken cancellationToken)
    {
        var result = await RunAsync(tool, arguments, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? new TweakResult(true, success) : new TweakResult(false, $"Windows reported an error: {FirstLine(result)}");
    }

    private async Task<TweakResult> RemoveStockPlansAsync(CancellationToken cancellationToken)
    {
        var active = await RunAsync("powercfg.exe", ["/getactivescheme"], cancellationToken).ConfigureAwait(false);
        var removed = 0;
        var skipped = new List<string>();
        foreach (var plan in StockPlans)
        {
            if (active.Output.Contains(plan, StringComparison.OrdinalIgnoreCase))
            {
                skipped.Add("the active plan");
                continue;
            }

            var result = await RunAsync("powercfg.exe", ["/delete", plan], cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                removed++;
            }
        }

        var note = skipped.Count > 0 ? " The active plan was kept (Windows cannot delete it)." : string.Empty;
        return new TweakResult(true, $"{Amount.Of(removed, "stock plan")} removed.{note} Use “Restore default power plans” to bring them back.");
    }

    private async Task<TweakResult> ClearIfeoAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_paths.BackupDirectory, "ifeo");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"ifeo-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.reg");
        var export = await RunAsync("reg.exe", ["export", $@"HKLM\{IfeoKey}", file, "/y"], cancellationToken).ConfigureAwait(false);
        if (export.ExitCode != 0 || !File.Exists(file))
        {
            return new TweakResult(false, $"Nothing was changed: the backup could not be written ({FirstLine(export)}).");
        }

        using var root = RegistryKey.OpenBaseKey(Win32Hive.LocalMachine, RegistryView.Registry64);
        using (var fingerprints = root.CreateSubKey(FingerprintKey, writable: true))
        {
            await using var written = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            fingerprints.SetValue(Path.GetFileName(file), Convert.ToHexString(await SHA256.HashDataAsync(written, cancellationToken).ConfigureAwait(false)));
        }

        using var key = root.OpenSubKey(IfeoKey, writable: true) ?? throw new IOException("The Image File Execution Options key is missing.");
        var failed = 0;
        var names = key.GetSubKeyNames();
        foreach (var name in names)
        {
            try
            {
                key.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
            {
                failed++;
            }
        }

        var detail = failed > 0 ? $" {failed} protected entr{(failed == 1 ? "y was" : "ies were")} kept." : string.Empty;
        return new TweakResult(true, $"{names.Length - failed} per-app entries cleared.{detail} Backup saved to {file}. Use “Restore app execution options” to undo.");
    }

    private async Task<TweakResult> RestoreIfeoAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_paths.BackupDirectory, "ifeo");
        var latest = Directory.Exists(folder)
            ? new DirectoryInfo(folder).GetFiles("ifeo-*.reg").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()
            : null;
        if (latest is null)
        {
            return new TweakResult(false, "There is no saved backup of the app execution options.");
        }

        // The file lies in a folder every program can write to, and these options can start programs. It stays open, so
        // nobody can change it between the check and the import.
        await using var guard = new FileStream(latest.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        var fingerprint = Convert.ToHexString(await SHA256.HashDataAsync(guard, cancellationToken).ConfigureAwait(false));
        using (var root = RegistryKey.OpenBaseKey(Win32Hive.LocalMachine, RegistryView.Registry64))
        using (var fingerprints = root.OpenSubKey(FingerprintKey, writable: false))
        {
            if (!string.Equals(fingerprints?.GetValue(latest.Name) as string, fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                return new TweakResult(false, fingerprints?.GetValue(latest.Name) is null
                    ? $"This backup is from an older avgstef, which could not protect it. Nothing was changed. If you trust the file, open it yourself: {latest.FullName}"
                    : $"The backup was changed after avgstef wrote it, so it was not used: {latest.FullName}");
            }
        }

        var result = await RunAsync("reg.exe", ["import", latest.FullName], cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0
            ? new TweakResult(true, $"App execution options restored from {latest.Name}.")
            : new TweakResult(false, $"Windows could not import the backup: {FirstLine(result)}");
    }

    internal static string? FindEdgeSetup()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var app = Path.Combine(programFiles, "Microsoft", "Edge", "Application");
        if (!Directory.Exists(app))
        {
            return null;
        }

        return new DirectoryInfo(app).GetDirectories()
            .Select(d => (Dir: d, Version: Version.TryParse(d.Name, out var v) ? v : null))
            .Where(x => x.Version is not null)
            .OrderByDescending(x => x.Version)
            .Select(x => Path.Combine(x.Dir.FullName, "Installer", "setup.exe"))
            .FirstOrDefault(File.Exists);
    }

    private static bool EdgeInstalled()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        return File.Exists(Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe"));
    }

    private async Task<TweakResult> UninstallEdgeAsync(CancellationToken cancellationToken)
    {
        var setup = FindEdgeSetup();
        if (setup is null || !EdgeInstalled())
        {
            return new TweakResult(false, "Microsoft Edge is not installed (or its official uninstaller is missing).");
        }

        // Microsoft's own uninstaller. WebView2 is a separate product and is left installed, so apps that need it keep working.
        var result = await _runner.RunAsync(setup, ["--uninstall", "--system-level", "--verbose-logging", "--force-uninstall"], null, cancellationToken).ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        return EdgeInstalled()
            ? new TweakResult(false, $"Edge's uninstaller did not remove it (exit code {result.ExitCode}). In some regions Microsoft only allows removal from Settings › Apps.")
            : new TweakResult(true, "Microsoft Edge was uninstalled. WebView2 stays installed. Use “Reinstall Microsoft Edge” to get it back.");
    }

    private TweakResult OpenEdgeDownload()
    {
        var opened = _shell.OpenUri(EdgeDownload);
        return opened.Succeeded
            ? new TweakResult(true, "Microsoft's official Edge download page is open in your browser.")
            : new TweakResult(false, opened.Message);
    }

    private Task<ProcessResult> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => _runner.RunAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), tool), arguments, null, cancellationToken);

    private static string FirstLine(ProcessResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(line) ? $"exit code {result.ExitCode}" : line;
    }
}
