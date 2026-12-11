using System.Globalization;
using System.Text.RegularExpressions;

namespace avgstef.Core.Software;

/// <summary>A package as reported by WinGet. <see cref="Source"/> is empty for software WinGet found locally but cannot update.</summary>
public sealed record WinGetPackage(string Name, string Id, string? Version, string? AvailableVersion, string? Source)
{
    public bool HasUpdate => !string.IsNullOrWhiteSpace(AvailableVersion);

    public bool IsFromRepository => !string.IsNullOrWhiteSpace(Source);
}

public enum SoftwareOperationKind
{
    Install,
    Uninstall,
    Upgrade,
}

public enum OperationOutcome
{
    /// <summary>The command succeeded and the result was checked afterwards.</summary>
    Succeeded,

    /// <summary>The command reported success but the result could not be checked.</summary>
    Unverified,

    Failed,
    Cancelled,
}

public sealed record SoftwareOperationRecord(
    long Id,
    DateTimeOffset Timestamp,
    SoftwareOperationKind Kind,
    string PackageId,
    string PackageName,
    string? Version,
    OperationOutcome Outcome,
    int? ExitCode,
    string Message);

public sealed record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>Runs a program without a shell, passing each argument separately (no quoting or injection issues).</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, Action<string>? onOutputLine, CancellationToken cancellationToken);
}

public sealed record WinGetCommandResult(int ExitCode, string Output)
{
    public bool Succeeded => ExitCode == 0;
}

public sealed class WinGetException : Exception
{
    public WinGetException(string message, int? exitCode = null, Exception? inner = null)
        : base(message, inner)
    {
        ExitCode = exitCode;
    }

    public int? ExitCode { get; }
}

public interface IWinGetClient
{
    /// <summary>Returns the WinGet version, or null when WinGet is not installed.</summary>
    Task<string?> GetVersionAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WinGetPackage>> SearchAsync(string query, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WinGetPackage>> ListInstalledAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WinGetPackage>> ListUpgradesAsync(CancellationToken cancellationToken = default);

    /// <summary>True or false when WinGet could tell; null when the check itself failed.</summary>
    Task<bool?> IsInstalledAsync(string packageId, CancellationToken cancellationToken = default);

    Task<WinGetCommandResult> RunOperationAsync(SoftwareOperationKind kind, WinGetPackage package, IProgress<string>? progress, CancellationToken cancellationToken = default);
}

public interface IOperationHistoryStore
{
    Task AddAsync(SoftwareOperationRecord record, CancellationToken cancellationToken = default);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<SoftwareOperationRecord>> GetRecentAsync(int limit, CancellationToken cancellationToken = default);
}

/// <summary>Known WinGet exit codes (HRESULTs) and readable descriptions.</summary>
public static class WinGetErrors
{
    public const int NoApplicationsFound = unchecked((int)0x8A150014);
    public const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    public const int PackageAlreadyInstalled = unchecked((int)0x8A150061);

    public static string Describe(int exitCode) => exitCode switch
    {
        0 => "Completed.",
        NoApplicationsFound => "No matching package was found.",
        UpdateNotApplicable => "No applicable update was found.",
        PackageAlreadyInstalled => "The package is already installed.",
        _ => string.Create(CultureInfo.InvariantCulture, $"WinGet exited with code 0x{exitCode:X8}."),
    };
}

/// <summary>Decides the outcome of an operation from WinGet's exit code and an independent check of the result.</summary>
public static class OperationVerifier
{
    /// <param name="targetReached">
    /// Install: the package is now installed. Uninstall: it is no longer installed. Upgrade: no update is pending any more.
    /// Null when the check could not be performed.
    /// </param>
    public static (OperationOutcome Outcome, string Message) Decide(SoftwareOperationKind kind, int exitCode, bool? targetReached)
    {
        var verb = kind switch
        {
            SoftwareOperationKind.Install => "Installed",
            SoftwareOperationKind.Uninstall => "Uninstalled",
            _ => "Updated",
        };

        var benignNonZero = (kind == SoftwareOperationKind.Install && exitCode == WinGetErrors.PackageAlreadyInstalled)
                            || (kind == SoftwareOperationKind.Upgrade && exitCode == WinGetErrors.UpdateNotApplicable);

        if (exitCode != 0 && !benignNonZero)
        {
            return (OperationOutcome.Failed, WinGetErrors.Describe(exitCode));
        }

        var prefix = benignNonZero ? WinGetErrors.Describe(exitCode) + " " : string.Empty;
        return targetReached switch
        {
            true => (OperationOutcome.Succeeded, prefix + verb + " and verified."),
            false => (OperationOutcome.Failed, $"WinGet reported success, but the check afterwards shows the change did not take effect."),
            null => (OperationOutcome.Unverified, prefix + "WinGet reported success, but the result could not be checked."),
        };
    }
}

/// <summary>
/// Parses WinGet's text tables. Columns are located from the header row (so it works with any display language),
/// progress spinners and colour codes are removed, and rows without an id (footers, notes) are skipped.
/// </summary>
public static partial class WinGetTableParser
{
    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex AnsiEscape();

    public static IReadOnlyList<string[]> ParseRows(string output, out int columnCount)
    {
        columnCount = 0;
        var rows = new List<string[]>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return rows;
        }

        var lines = output.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Select(CleanLine)
            .ToList();

        var separator = lines.FindIndex(l => l.Length >= 10 && l.All(c => c is '-' or '─'));
        if (separator < 1)
        {
            return rows;
        }

        var header = lines[separator - 1];
        var starts = new List<int>();
        for (var i = 0; i < header.Length; i++)
        {
            if (header[i] != ' ' && (i == 0 || header[i - 1] == ' '))
            {
                starts.Add(i);
            }
        }

        if (starts.Count > 0)
        {
            // Leftover spinner padding can indent the header; data rows always start at column 0.
            starts[0] = 0;
        }

        columnCount = starts.Count;
        if (columnCount < 2)
        {
            return rows;
        }

        for (var r = separator + 1; r < lines.Count; r++)
        {
            var line = lines[r];
            if (string.IsNullOrWhiteSpace(line))
            {
                break;
            }

            // Real rows are padded, so the character just before the Id column is a space. Footers ("3 upgrades available.") are not.
            if (starts[1] > 0 && starts[1] <= line.Length && line[starts[1] - 1] != ' ')
            {
                continue;
            }

            var cells = new string[columnCount];
            for (var c = 0; c < columnCount; c++)
            {
                var start = starts[c];
                var end = c + 1 < columnCount ? starts[c + 1] : line.Length;
                cells[c] = start < line.Length ? line[start..Math.Min(end, line.Length)].Trim() : string.Empty;
            }

            if (cells[1].Length == 0 || cells[1].Contains(' ', StringComparison.Ordinal))
            {
                continue;
            }

            rows.Add(cells);
        }

        return rows;
    }

    /// <summary><c>winget search</c>: Name, Id, Version, [Match], Source.</summary>
    public static IReadOnlyList<WinGetPackage> ParseSearch(string output)
        => ParseRows(output, out var count)
            .Select(c => new WinGetPackage(c[0], c[1], Cell(c, 2), null, count >= 4 ? Cell(c, count - 1) : null))
            .ToList();

    /// <summary><c>winget list</c>: Name, Id, Version, [Available], [Source].</summary>
    public static IReadOnlyList<WinGetPackage> ParseList(string output)
        => ParseRows(output, out var count)
            .Select(c => count switch
            {
                >= 5 => new WinGetPackage(c[0], c[1], Cell(c, 2), Cell(c, 3), Cell(c, 4)),
                4 => new WinGetPackage(c[0], c[1], Cell(c, 2), null, Cell(c, 3)),
                _ => new WinGetPackage(c[0], c[1], Cell(c, 2), null, null),
            })
            .ToList();

    /// <summary><c>winget upgrade</c>: Name, Id, Version, Available, Source.</summary>
    public static IReadOnlyList<WinGetPackage> ParseUpgrades(string output)
        => ParseRows(output, out var count)
            .Where(c => count >= 4 && !string.IsNullOrEmpty(Cell(c, 3)))
            .Select(c => new WinGetPackage(c[0], c[1], Cell(c, 2), Cell(c, 3), count >= 5 ? Cell(c, 4) : null))
            .ToList();

    /// <summary>The last meaningful line of live output, for showing progress.</summary>
    public static string? ProgressLine(string rawLine)
    {
        var line = CleanLine(rawLine).Trim();
        return line.Length == 0 || line.All(c => c is '-' or '\\' or '|' or '/' or ' ') ? null : line;
    }

    private static string? Cell(string[] cells, int index)
        => index < cells.Length && cells[index].Length > 0 ? cells[index] : null;

    private static string CleanLine(string line)
    {
        // Progress output rewrites the line with carriage returns; keep only what was finally shown.
        var lastReturn = line.LastIndexOf('\r');
        if (lastReturn >= 0)
        {
            line = line[(lastReturn + 1)..];
        }

        return AnsiEscape().Replace(line, string.Empty).TrimEnd();
    }
}
