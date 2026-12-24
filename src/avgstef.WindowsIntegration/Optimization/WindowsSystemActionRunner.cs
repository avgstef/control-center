using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using avgstef.Core.Optimization;
using avgstef.Core.Software;
using Microsoft.Extensions.Logging;

namespace avgstef.WindowsIntegration.Optimization;

/// <summary>
/// Runs <see cref="SystemAction"/>s with Windows' own tools: bcdedit, powercfg, the Task Scheduler, the Memory Manager
/// agent and netsh. Programs are started from System32 by full path with separate arguments (no shell), and every
/// argument is checked against a fixed allow-list, so a catalog entry can never turn into an arbitrary command.
/// </summary>
public sealed class WindowsSystemActionRunner : ISystemActionRunner
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(4);
    private static readonly string[] MemoryFeatures = ["MemoryCompression", "PageCombining"];
    private static readonly string[] CongestionProviders = ["CTCP", "CUBIC", "NewReno", "DCTCP", "BBR2"];
    private static readonly string[] TcpSettings = ["CongestionProvider", "AutoTuningLevelLocal"];
    private static readonly string[] AutoTuningLevels = ["Normal", "Disabled", "Restricted", "HighlyRestricted", "Experimental"];

    private readonly IProcessRunner _runner;
    private readonly ILogger<WindowsSystemActionRunner> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTime At, string Output)? _bootCache;
    private (DateTime At, Dictionary<string, string> Values)? _psCache;

    public WindowsSystemActionRunner(IProcessRunner runner, ILogger<WindowsSystemActionRunner> logger)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<SystemActionState> ReadAsync(SystemAction action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            return action.Kind switch
            {
                SystemActionKind.BootSetting => await ReadBootAsync(action, cancellationToken).ConfigureAwait(false),
                SystemActionKind.PowerSetting => await ReadPowerSettingAsync(action, cancellationToken).ConfigureAwait(false),
                SystemActionKind.ScheduledTask => await Task.Run(() => ReadTask(action.Target), cancellationToken).ConfigureAwait(false),
                SystemActionKind.MemoryAgent or SystemActionKind.TcpSetting => await ReadPowerShellValueAsync(action, cancellationToken).ConfigureAwait(false),
                SystemActionKind.PowerPlan => await ReadActivePlanAsync(cancellationToken).ConfigureAwait(false),
                _ => SystemActionState.Missing,
            };
        }
        catch (Exception ex) when (IsToolError(ex))
        {
            _logger.LogWarning(ex, "Reading {Action} failed", action.DisplayText);
            return new SystemActionState(true, null, ex.Message);
        }
    }

    public async Task<string?> ApplyAsync(SystemAction action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        var current = await ReadAsync(action, cancellationToken).ConfigureAwait(false);
        if (current.Error is null && ISystemActionRunner.Matches(action, current.Current))
        {
            return null;
        }

        var value = action.DcValue is null ? action.Value : $"{action.Value}/{action.DcValue}";
        return await SetAsync(action, value, isRestore: false, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string?> RestoreAsync(SystemAction action, string? previous, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        // What is as before needs no tool: "Disable-MMAgent", for example, fails without the SysMain service even when there is
        // nothing to change. A power plan is different, because avgstef's own copy of the plan has to go as well.
        if (action.Kind != SystemActionKind.PowerPlan)
        {
            var current = await ReadAsync(action, cancellationToken).ConfigureAwait(false);
            if (current is { Available: true, Error: null } && string.Equals(current.Current, previous, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return await SetAsync(action, previous, isRestore: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> SetAsync(SystemAction action, string? value, bool isRestore, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _bootCache = null;
            _psCache = null;
            return action.Kind switch
            {
                SystemActionKind.BootSetting => await SetBootAsync(action.Target, value, cancellationToken).ConfigureAwait(false),
                SystemActionKind.PowerSetting => await SetPowerSettingAsync(action.Target, value, cancellationToken).ConfigureAwait(false),
                SystemActionKind.ScheduledTask => await Task.Run(() => SetTask(action.Target, value), cancellationToken).ConfigureAwait(false),
                SystemActionKind.MemoryAgent => await SetMemoryAgentAsync(action.Target, value, cancellationToken).ConfigureAwait(false),
                SystemActionKind.TcpSetting => await SetTcpAsync(action.Target, value, cancellationToken).ConfigureAwait(false),
                SystemActionKind.PowerPlan => isRestore
                    ? await RestorePlanAsync(action.Value, value, cancellationToken).ConfigureAwait(false)
                    : await ActivatePlanAsync(action.Target, action.Value, cancellationToken).ConfigureAwait(false),
                _ => "Unknown action.",
            };
        }
        catch (Exception ex) when (IsToolError(ex))
        {
            _logger.LogError(ex, "Running {Action} failed", action.DisplayText);
            return ex.Message;
        }
        finally
        {
            _bootCache = null;
            _psCache = null;
            _gate.Release();
        }
    }

    // ------------------------------------------------------------------ Boot configuration (bcdedit)

    private async Task<SystemActionState> ReadBootAsync(SystemAction action, CancellationToken cancellationToken)
    {
        if (!IsSafeToken(action.Target))
        {
            return SystemActionState.Missing;
        }

        var cache = _bootCache;
        string output;
        if (cache is { } c && DateTime.UtcNow - c.At < CacheLifetime)
        {
            output = c.Output;
        }
        else
        {
            var result = await RunAsync("bcdedit.exe", ["/enum", "{current}"], cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                return new SystemActionState(true, null, "The boot configuration could not be read (run avgstef as administrator).");
            }

            output = result.Output;
            _bootCache = (DateTime.UtcNow, output);
        }

        return new SystemActionState(true, ParseBootValue(output, action.Target));
    }

    /// <summary>Finds an element's value in <c>bcdedit /enum</c> output; null when it is not set.</summary>
    internal static string? ParseBootValue(string output, string element)
    {
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length <= element.Length || !line.StartsWith(element, StringComparison.OrdinalIgnoreCase) || !char.IsWhiteSpace(line[element.Length]))
            {
                continue;
            }

            return NormalizeBoolean(line[element.Length..].Trim());
        }

        return null;
    }

    private static readonly string[] LocalizedYes = ["Yes", "Ja", "Oui", "Sí", "Si", "Sim", "Igen", "Tak", "Ano", "Áno", "Da", "Да", "Так", "Evet", "Kyllä", "Ναι", "Taip", "Jah", "Jā", "是", "はい", "예"];
    private static readonly string[] LocalizedNo = ["No", "Nein", "Non", "Não", "Nao", "Nem", "Nie", "Ne", "Nu", "Нет", "Ні", "Hayır", "Nee", "Ei", "Nej", "Όχι", "否", "いいえ", "아니요"];

    /// <summary>bcdedit prints Yes/No in the display language; avgstef compares and restores the English words it accepts.</summary>
    internal static string NormalizeBoolean(string value)
        => LocalizedYes.Contains(value, StringComparer.OrdinalIgnoreCase) ? "Yes"
            : LocalizedNo.Contains(value, StringComparer.OrdinalIgnoreCase) ? "No"
            : value;

    private async Task<string?> SetBootAsync(string element, string? value, CancellationToken cancellationToken)
    {
        if (!IsSafeToken(element) || (value is not null && value.Length > 0 && !IsSafeToken(value)))
        {
            return "Refused: unexpected boot setting.";
        }

        var result = string.IsNullOrEmpty(value)
            ? await RunAsync("bcdedit.exe", ["/deletevalue", "{current}", element], cancellationToken).ConfigureAwait(false)
            : await RunAsync("bcdedit.exe", ["/set", "{current}", element, value], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            return null;
        }

        // Removing a value that is not there is not an error for us.
        if (string.IsNullOrEmpty(value))
        {
            var check = await RunAsync("bcdedit.exe", ["/enum", "{current}"], cancellationToken).ConfigureAwait(false);
            if (check.ExitCode == 0 && ParseBootValue(check.Output, element) is null)
            {
                return null;
            }
        }

        return FirstLine(result);
    }

    // ------------------------------------------------------------------ Power plan settings (powercfg)

    private async Task<SystemActionState> ReadPowerSettingAsync(SystemAction action, CancellationToken cancellationToken)
    {
        if (SplitSetting(action.Target) is not { } setting)
        {
            return SystemActionState.Missing;
        }

        var result = await RunAsync("powercfg.exe", ["/qh", "scheme_current", setting.Group, setting.Name], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return SystemActionState.Missing;
        }

        var parsed = ParsePowerIndexes(result.Output);
        return parsed is null ? SystemActionState.Missing : new SystemActionState(true, parsed);
    }

    /// <summary>
    /// Reads the current plugged-in and battery indexes from <c>powercfg /q</c> output. They are the last two lines with a
    /// hexadecimal value, whatever the display language. Returns "ac/dc" in decimal, or null.
    /// </summary>
    internal static string? ParsePowerIndexes(string output)
    {
        var values = new List<long>();
        foreach (var raw in output.Split('\n'))
        {
            var match = HexValue().Match(raw);
            if (match.Success && raw.Contains(':', StringComparison.Ordinal))
            {
                values.Add(long.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            }
        }

        return values.Count < 2 ? null : $"{values[^2].ToString(CultureInfo.InvariantCulture)}/{values[^1].ToString(CultureInfo.InvariantCulture)}";
    }

    private async Task<string?> SetPowerSettingAsync(string target, string? value, CancellationToken cancellationToken)
    {
        if (SplitSetting(target) is not { } setting || value is null)
        {
            return value is null ? null : "Refused: unexpected power setting.";
        }

        var parts = value.Split('/');
        if (!parts.All(p => int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
        {
            return "Refused: unexpected power setting value.";
        }

        var ac = await RunAsync("powercfg.exe", ["/setacvalueindex", "scheme_current", setting.Group, setting.Name, parts[0]], cancellationToken).ConfigureAwait(false);
        if (ac.ExitCode != 0)
        {
            return FirstLine(ac);
        }

        if (parts.Length > 1)
        {
            var dc = await RunAsync("powercfg.exe", ["/setdcvalueindex", "scheme_current", setting.Group, setting.Name, parts[1]], cancellationToken).ConfigureAwait(false);
            if (dc.ExitCode != 0)
            {
                return FirstLine(dc);
            }
        }

        var activate = await RunAsync("powercfg.exe", ["/setactive", "scheme_current"], cancellationToken).ConfigureAwait(false);
        return activate.ExitCode == 0 ? null : FirstLine(activate);
    }

    private static (string Group, string Name)? SplitSetting(string target)
    {
        var parts = target.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 && parts.All(IsSafeToken) ? (parts[0], parts[1]) : null;
    }

    // ------------------------------------------------------------------ Power plans

    private async Task<SystemActionState> ReadActivePlanAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync("powercfg.exe", ["/getactivescheme"], cancellationToken).ConfigureAwait(false);
        var match = GuidValue().Match(result.Output);
        return result.ExitCode == 0 && match.Success
            ? new SystemActionState(true, match.Value.ToLowerInvariant())
            : new SystemActionState(true, null, "The active power plan could not be read.");
    }

    private async Task<string?> ActivatePlanAsync(string template, string planGuid, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(template, out _) || !Guid.TryParse(planGuid, out _))
        {
            return "Refused: unexpected power plan.";
        }

        var list = await RunAsync("powercfg.exe", ["/list"], cancellationToken).ConfigureAwait(false);
        if (!list.Output.Contains(planGuid, StringComparison.OrdinalIgnoreCase))
        {
            var copy = await RunAsync("powercfg.exe", ["/duplicatescheme", template, planGuid], cancellationToken).ConfigureAwait(false);
            if (copy.ExitCode != 0)
            {
                return $"Windows could not create the plan on this PC ({FirstLine(copy)}).";
            }
        }

        var activate = await RunAsync("powercfg.exe", ["/setactive", planGuid], cancellationToken).ConfigureAwait(false);
        return activate.ExitCode == 0 ? null : FirstLine(activate);
    }

    private async Task<string?> RestorePlanAsync(string planGuid, string? previous, CancellationToken cancellationToken)
    {
        if (previous is null || !Guid.TryParse(previous, out _) || !Guid.TryParse(planGuid, out _))
        {
            return "The previous power plan is unknown; choose one in Control Panel › Power Options.";
        }

        var activate = await RunAsync("powercfg.exe", ["/setactive", previous], cancellationToken).ConfigureAwait(false);
        if (activate.ExitCode != 0)
        {
            return FirstLine(activate);
        }

        if (!string.Equals(previous, planGuid, StringComparison.OrdinalIgnoreCase))
        {
            // Remove avgstef's copy; failure only leaves an unused plan behind.
            await RunAsync("powercfg.exe", ["/delete", planGuid], cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    // ------------------------------------------------------------------ Scheduled tasks (Task Scheduler COM API)

    private static SystemActionState ReadTask(string path)
    {
        var task = OpenTask(path, out var service);
        try
        {
            return task is null ? SystemActionState.Missing : new SystemActionState(true, (bool)task.Enabled ? "Enabled" : "Disabled");
        }
        finally
        {
            Release(task);
            Release(service);
        }
    }

    private static string? SetTask(string path, string? value)
    {
        var task = OpenTask(path, out var service);
        try
        {
            if (task is null)
            {
                return value is null ? null : "The scheduled task no longer exists.";
            }

            task.Enabled = !string.Equals(value, "Disabled", StringComparison.OrdinalIgnoreCase);
            return null;
        }
        finally
        {
            Release(task);
            Release(service);
        }
    }

    private static dynamic? OpenTask(string path, out dynamic? service)
    {
        service = null;
        var split = path.LastIndexOf('\\');
        if (split < 0 || path.IndexOfAny(['"', '\r', '\n']) >= 0)
        {
            return null;
        }

        var folderPath = split == 0 ? "\\" : path[..split];
        var name = path[(split + 1)..];
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("The Task Scheduler is not available.");
        service = Activator.CreateInstance(type) ?? throw new InvalidOperationException("The Task Scheduler is not available.");
        service.Connect();
        dynamic? folder = null;
        try
        {
            folder = service.GetFolder(folderPath);
            return folder.GetTask(name);
        }
        catch (Exception ex) when (IsNotFound(ex))
        {
            return null;
        }
        finally
        {
            Release(folder);
        }
    }

    /// <summary>.NET turns "not found" from the Task Scheduler into its own file errors.</summary>
    private static bool IsNotFound(Exception ex)
        => ex is FileNotFoundException or DirectoryNotFoundException || ex.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003);

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
        {
            Marshal.FinalReleaseComObject(com);
        }
    }

    // ------------------------------------------------------------------ Memory agent and TCP (PowerShell / netsh)

    private async Task<SystemActionState> ReadPowerShellValueAsync(SystemAction action, CancellationToken cancellationToken)
    {
        var key = $"{action.Kind}:{action.Target}";
        string[] allowed = action.Kind == SystemActionKind.MemoryAgent ? MemoryFeatures : TcpSettings;
        if (!allowed.Contains(action.Target, StringComparer.Ordinal))
        {
            return SystemActionState.Missing;
        }

        var cache = _psCache;
        Dictionary<string, string> values;
        if (cache is { } c && DateTime.UtcNow - c.At < CacheLifetime && c.Values.Count > 0)
        {
            values = c.Values;
        }
        else
        {
            // One fixed script reads every value avgstef needs, so the status page starts PowerShell once.
            const string Script = "$ErrorActionPreference='SilentlyContinue';" +
                "$m=Get-MMAgent; if($m){'MemoryAgent:MemoryCompression='+$m.MemoryCompression; 'MemoryAgent:PageCombining='+$m.PageCombining};" +
                "$t=Get-NetTCPSetting -SettingName Internet | Select-Object -First 1; if($t){'TcpSetting:CongestionProvider='+$t.CongestionProvider; 'TcpSetting:AutoTuningLevelLocal='+$t.AutoTuningLevelLocal}";
            var result = await RunAsync("WindowsPowerShell\\v1.0\\powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", Script], cancellationToken).ConfigureAwait(false);
            values = ParseKeyValues(result.Output);
            _psCache = (DateTime.UtcNow, values);
        }

        return values.TryGetValue(key, out var value)
            ? new SystemActionState(true, value)
            : new SystemActionState(true, null, action.Kind == SystemActionKind.MemoryAgent
                ? "The memory manager settings could not be read (run avgstef as administrator)."
                : "The TCP settings could not be read.");
    }

    internal static Dictionary<string, string> ParseKeyValues(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0 && separator < line.Length - 1)
            {
                values[line[..separator]] = line[(separator + 1)..];
            }
        }

        return values;
    }

    private async Task<string?> SetMemoryAgentAsync(string feature, string? value, CancellationToken cancellationToken)
    {
        if (!MemoryFeatures.Contains(feature, StringComparer.Ordinal) || value is null)
        {
            return value is null ? null : "Refused: unexpected memory setting.";
        }

        var enable = string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);
        var script = $"$ErrorActionPreference='Stop'; {(enable ? "Enable" : "Disable")}-MMAgent -{feature}";
        var result = await RunAsync("WindowsPowerShell\\v1.0\\powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script], cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? null : $"{FirstLine(result)} (the SysMain service must be running to change this)";
    }

    private async Task<string?> SetTcpAsync(string setting, string? value, CancellationToken cancellationToken)
    {
        if (value is null)
        {
            return null;
        }

        string[] arguments;
        if (setting == "CongestionProvider" && CongestionProviders.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            arguments = ["int", "tcp", "set", "supplemental", "template=internet", $"congestionprovider={value.ToLowerInvariant()}"];
        }
        else if (setting == "AutoTuningLevelLocal" && AutoTuningLevels.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            arguments = ["int", "tcp", "set", "global", $"autotuninglevel={value.ToLowerInvariant()}"];
        }
        else
        {
            return "Refused: unexpected TCP setting.";
        }

        var result = await RunAsync("netsh.exe", arguments, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? null : FirstLine(result);
    }

    // ------------------------------------------------------------------ Helpers

    private Task<ProcessResult> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => _runner.RunAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), tool), arguments, null, cancellationToken);

    private static bool IsToolError(Exception ex)
        => ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or COMException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException;

    private static string FirstLine(ProcessResult result)
    {
        var text = string.IsNullOrWhiteSpace(result.Error) ? result.Output : result.Error;
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrWhiteSpace(line) ? $"exit code {result.ExitCode}" : line;
    }

    /// <summary>Letters, digits, underscores, dots and dashes only: safe as a single tool argument.</summary>
    internal static bool IsSafeToken(string text) => text.Length is > 0 and <= 64 && text.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '.');

    private static readonly Regex HexValueRegex = new(@"0x([0-9a-fA-F]{1,8})\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex GuidValueRegex = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static Regex HexValue() => HexValueRegex;

    private static Regex GuidValue() => GuidValueRegex;
}
