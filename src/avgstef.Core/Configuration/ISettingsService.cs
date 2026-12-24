namespace avgstef.Core.Configuration;

public enum SettingsLoadOutcome
{
    /// <summary>The file was read and every value was valid.</summary>
    Loaded,

    /// <summary>The file was read but some values were repaired.</summary>
    LoadedWithCorrections,

    /// <summary>No file existed; defaults were written.</summary>
    CreatedDefaults,

    /// <summary>The file was not valid JSON; it was backed up and defaults were written.</summary>
    RecoveredFromCorruptFile,

    /// <summary>The file could not be accessed; defaults are used in memory only.</summary>
    UsingDefaultsFileUnreadable,
}

public sealed record SettingsLoadResult(SettingsLoadOutcome Outcome, IReadOnlyList<string> Issues, string? BackupPath);

public interface ISettingsService
{
    /// <summary>A copy of the active settings. Mutating it has no effect until passed to <see cref="SaveAsync"/>.</summary>
    AppSettings Current { get; }

    string SettingsFilePath { get; }

    /// <summary>Raised after settings are saved. May be raised on a background thread.</summary>
    event EventHandler<AppSettings>? SettingsChanged;

    Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Replaces everything. To change single values use <see cref="UpdateAsync"/>, which cannot undo somebody else's change.</summary>
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Changes the newest settings and saves them. Two changes at the same moment are both kept.</summary>
    Task UpdateAsync(Action<AppSettings> change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        var copy = Current.Clone();
        change(copy);
        return SaveAsync(copy, cancellationToken);
    }
}
