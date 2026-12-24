using System.Globalization;
using System.Text.Json;

namespace avgstef.Core.Optimization;

public enum TweakLevel
{
    Safe,
    Balanced,
    Aggressive,
}

/// <summary>The one-click presets a tweak belongs to. A tweak can be in several, or in none (manual only).</summary>
[Flags]
public enum TweakPreset
{
    None = 0,
    PowerSaver = 1,
    Balanced = 2,
    Gaming = 4,
    ExtremePerformance = 8,
}

public enum RiskLevel
{
    Low,
    Medium,
    High,
}

public enum RegistryHive
{
    CurrentUser,
    LocalMachine,
}

/// <summary>Tweaks only write <see cref="DWord"/> and <see cref="String"/>; the others exist so a backup keeps any original exactly.</summary>
public enum RegistryValueType
{
    DWord,
    String,
    ExpandString,
    MultiString,
    QWord,
    Binary,
}

/// <summary>When a tweak's change becomes visible.</summary>
public enum TweakEffect
{
    Immediate,
    ExplorerRestart,
    SignOut,
    Restart,
}

/// <summary>One registry value a tweak sets. <see cref="Value"/> is an int for DWORD or a string.</summary>
/// <param name="RequiresKey">
/// Only change this value when its key already exists (for example a Windows service that may not be installed).
/// avgstef never creates such a key, so it cannot invent a service entry.
/// </param>
/// <param name="GuardKey">Only change this value when this key exists (for example the service a Parameters key belongs to).</param>
/// <param name="Filter">
/// For a <see cref="KeyPath"/> with <c>*</c> segments: <c>ValueName=text1|text2</c>. A matched key is only used when that
/// value, read from the key where the last <c>*</c> was expanded, contains one of the texts (case-insensitive).
/// </param>
public sealed record RegistryChange(
    RegistryHive Hive,
    string KeyPath,
    string ValueName,
    RegistryValueType Type,
    object Value,
    string WindowsDefault,
    bool RequiresKey = false,
    string? GuardKey = null,
    string? Filter = null)
{
    public string DisplayPath => $"{(Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM")}\\{KeyPath}\\{(ValueName.Length == 0 ? "(Default)" : ValueName)}";

    /// <summary>True when <see cref="KeyPath"/> contains <c>*</c> segments that are expanded to the matching keys on this PC.</summary>
    public bool IsPattern => KeyPath.Split('\\').Any(p => p == "*");

    public string ValueText => RegistryValueFormat.Format(Value);
}

/// <summary>A documented, reversible system tweak.</summary>
public sealed record TweakDefinition(
    string Id,
    string Name,
    string Category,
    string Description,
    string Benefit,
    string Drawbacks,
    RiskLevel Risk,
    TweakLevel Level,
    TweakEffect Effect,
    IReadOnlyList<RegistryChange> Changes,
    int MinimumBuild = 0,
    TweakPreset Presets = TweakPreset.None,
    bool ManualOnly = false,
    string? Caution = null,
    IReadOnlyList<SystemAction>? Actions = null)
{
    /// <summary>Values that earlier versions of avgstef changed with this tweak. They are only used to undo.</summary>
    public IReadOnlyList<RegistryChange> Formerly { get; init; } = [];

    /// <summary>The last build of Windows that lets a program change this. Newer ones protect the place or do not read it any more.</summary>
    public int MaximumBuild { get; init; } = int.MaxValue;

    public bool Supports(int build) => build >= MinimumBuild && build <= MaximumBuild;

    /// <summary>Why avgstef no longer offers this tweak, or null. A retired tweak can only be undone.</summary>
    public string? RetiredBecause { get; init; }

    public bool IsRetired => RetiredBecause is not null;

    /// <summary>
    /// True when a saved original belongs to this tweak. Backups lie in a file that every program can change, and undo
    /// runs with administrator rights, so nothing is written to a place that the tweak itself does not list.
    /// </summary>
    public bool Owns(TweakBackupEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var key = entry.KeyPath.Split('\\');
        if (entry.CreatedKeyRoot is { } created)
        {
            var root = created.Split('\\');
            if (created.Length == 0 || root.Length > key.Length || !root.SequenceEqual(key.Take(root.Length), StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return Changes.Concat(Formerly).Any(c =>
        {
            var pattern = c.KeyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return c.Hive == entry.Hive
                && string.Equals(c.ValueName, entry.ValueName, StringComparison.OrdinalIgnoreCase)
                && pattern.Length == key.Length
                && pattern.Zip(key).All(p => p.Second.Length > 0 && (p.First == "*" || string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)));
        });
    }

    /// <summary>Changes made with Windows' own tools (boot settings, power plan, scheduled tasks…), in order.</summary>
    public IReadOnlyList<SystemAction> SystemActions => Actions ?? [];

    /// <summary>Expert tweaks carry a caution: they are never part of a preset and ask for confirmation.</summary>
    public bool HasCaution => !string.IsNullOrWhiteSpace(Caution);

    /// <summary>
    /// Presets that select this tweak. When none are given, the risk tier decides: Safe tweaks are in every preset,
    /// Balanced ones in Balanced, Gaming and Extreme Performance, Aggressive ones in Extreme Performance only.
    /// </summary>
    public TweakPreset EffectivePresets => ManualOnly || HasCaution || IsRetired
        ? TweakPreset.None
        : Presets != TweakPreset.None
            ? Presets
            : Level switch
            {
                TweakLevel.Safe => TweakPreset.PowerSaver | TweakPreset.Balanced | TweakPreset.Gaming | TweakPreset.ExtremePerformance,
                TweakLevel.Balanced => TweakPreset.Balanced | TweakPreset.Gaming | TweakPreset.ExtremePerformance,
                _ => TweakPreset.ExtremePerformance,
            };

    public bool IsIn(TweakPreset preset) => (EffectivePresets & preset) != 0;

    public bool RequiresAdministrator => Changes.Any(c => c.Hive == RegistryHive.LocalMachine) || SystemActions.Count > 0;

    public string EffectText => Effect switch
    {
        TweakEffect.Immediate => "Takes effect immediately",
        TweakEffect.ExplorerRestart => "Takes effect after Explorer restarts",
        TweakEffect.SignOut => "Takes effect after you sign out",
        _ => "Takes effect after a restart (never forced)",
    };
}

public enum TweakState
{
    NotApplied,
    Applied,
    Partial,
    Unsupported,
}

public sealed record TweakStatus(TweakDefinition Tweak, TweakState State, IReadOnlyList<string> CurrentValues, bool HasBackup);

public sealed record TweakResult(bool Succeeded, string Message);

/// <summary>What a registry value looked like before avgstef changed it.</summary>
/// <param name="CreatedKeyRoot">The topmost key avgstef had to create, deleted again on undo. Null when the key already existed.</param>
public sealed record TweakBackupEntry(
    string TweakId,
    RegistryHive Hive,
    string KeyPath,
    string ValueName,
    bool ValueExisted,
    RegistryValueType? Type,
    string? Value,
    string? CreatedKeyRoot,
    DateTimeOffset SavedAt)
{
    /// <summary>Backups of <see cref="SystemAction"/>s use a key path starting with this prefix.</summary>
    public const string ActionPrefix = "action:";

    public bool IsSystemAction => KeyPath.StartsWith(ActionPrefix, StringComparison.Ordinal);
}

public sealed record RegistryReadResult(bool KeyExists, bool ValueExists, RegistryValueType? Type, object? Value);

/// <summary>Registry access used by the tweak engine. Implementations throw UnauthorizedAccessException, SecurityException or IOException on failure.</summary>
public interface IRegistryAccess
{
    RegistryReadResult Read(RegistryHive hive, string keyPath, string valueName);

    /// <summary>Returns the path of the topmost missing key along <paramref name="keyPath"/>, or null when the full path exists.</summary>
    string? FindTopmostMissingKey(RegistryHive hive, string keyPath);

    /// <summary>Writes a value, creating keys as needed.</summary>
    void Write(RegistryHive hive, string keyPath, string valueName, RegistryValueType type, object value);

    void DeleteValue(RegistryHive hive, string keyPath, string valueName);

    /// <summary>
    /// Deletes a key avgstef created, and its parents up to <paramref name="topmost"/>, as long as they are empty.
    /// Keys that hold anything else stay.
    /// </summary>
    void DeleteEmptyKeys(RegistryHive hive, string keyPath, string topmost);

    /// <summary>Names of the direct subkeys of a key; empty when the key is missing or cannot be read.</summary>
    IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string keyPath) => [];
}

/// <summary>What a <see cref="SystemAction"/> changes, using Windows' own tools.</summary>
public enum SystemActionKind
{
    /// <summary>A boot configuration value (<c>bcdedit</c>). Target: element name. Value: new value, or empty to remove it.</summary>
    BootSetting,

    /// <summary>A setting of the active power plan (<c>powercfg</c>). Target: "SUB_GROUP SETTING". Value: plugged-in index, <see cref="SystemAction.DcValue"/> for battery.</summary>
    PowerSetting,

    /// <summary>A scheduled task. Target: full task path. Value: "Disabled" or "Enabled".</summary>
    ScheduledTask,

    /// <summary>A Memory Manager agent feature (<c>Set-MMAgent</c>). Target: MemoryCompression or PageCombining. Value: True or False.</summary>
    MemoryAgent,

    /// <summary>A TCP setting of the Internet template. Target: CongestionProvider or AutoTuningLevelLocal. Value: CTCP, CUBIC, Normal…</summary>
    TcpSetting,

    /// <summary>Activates a power plan made from a Windows template. Target: template GUID. Value: GUID of avgstef's copy.</summary>
    PowerPlan,
}

/// <summary>A reversible change made with a Windows tool instead of a registry write. Every argument is fixed in avgstef's catalog.</summary>
public sealed record SystemAction(SystemActionKind Kind, string Target, string Value, string WindowsDefault, string? DcValue = null)
{
    public string BackupKey => $"{TweakBackupEntry.ActionPrefix}{Kind}:{Target}";

    public string DisplayText => Kind switch
    {
        SystemActionKind.BootSetting => Value.Length == 0 ? $"bcdedit /deletevalue {Target}" : $"bcdedit /set {Target} {Value}",
        SystemActionKind.PowerSetting => DcValue is null ? $"powercfg {Target} = {Value} (plugged in)" : $"powercfg {Target} = {Value} / {DcValue} (battery)",
        SystemActionKind.ScheduledTask => $"Task {Target} → {Value}",
        SystemActionKind.MemoryAgent => $"MMAgent {Target} = {Value}",
        SystemActionKind.TcpSetting => $"TCP {Target} = {Value}",
        _ => $"Power plan {Target}",
    };
}

/// <summary>The state of a <see cref="SystemAction"/> on this PC.</summary>
/// <param name="Available">False when the setting or task does not exist here (the action is then skipped).</param>
/// <param name="Current">The current value, normalised so it compares with <see cref="SystemAction.Value"/>; for power settings "ac" or "ac/dc".</param>
public sealed record SystemActionState(bool Available, string? Current, string? Error = null)
{
    public static SystemActionState Missing { get; } = new(false, null);
}

/// <summary>Reads, applies and restores <see cref="SystemAction"/>s. Implementations never run anything but the fixed Windows tools.</summary>
public interface ISystemActionRunner
{
    Task<SystemActionState> ReadAsync(SystemAction action, CancellationToken cancellationToken = default);

    /// <summary>Applies the action. Returns null on success or a readable error.</summary>
    Task<string?> ApplyAsync(SystemAction action, CancellationToken cancellationToken = default);

    /// <summary>Puts back a value captured by <see cref="ReadAsync"/>. Null <paramref name="previous"/> means it was not set.</summary>
    Task<string?> RestoreAsync(SystemAction action, string? previous, CancellationToken cancellationToken = default);

    /// <summary>True when <paramref name="current"/> already matches what the action sets.</summary>
    static bool Matches(SystemAction action, string? current)
    {
        var wanted = action.DcValue is null ? action.Value : $"{action.Value}/{action.DcValue}";
        if (action.Kind == SystemActionKind.BootSetting && action.Value.Length == 0)
        {
            return current is null;
        }

        if (action.Kind == SystemActionKind.PowerSetting && action.DcValue is null && current is not null)
        {
            current = current.Split('/')[0];
        }

        return current is not null && string.Equals(current.Trim(), wanted, StringComparison.OrdinalIgnoreCase);
    }
}

public interface ITweakBackupStore
{
    Task SaveAsync(IReadOnlyList<TweakBackupEntry> entries, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TweakBackupEntry>> GetAsync(string tweakId, CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<string>> GetTweakIdsWithBackupAsync(CancellationToken cancellationToken = default);

    Task DeleteAsync(string tweakId, CancellationToken cancellationToken = default);
}

public static class RegistryValueFormat
{
    public static string Format(object? value) => value switch
    {
        null => "not set",
        int i => i.ToString(CultureInfo.InvariantCulture),
        string s when s.Length == 0 => "(empty)",
        string s => s,
        string[] list => string.Join("; ", list),
        byte[] bytes => bytes.Length <= 16 ? Convert.ToHexString(bytes) : $"{Convert.ToHexString(bytes, 0, 16)}… ({bytes.Length} bytes)",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    public static bool AreEqual(object? a, object? b)
        => a is not null && b is not null && string.Equals(Format(a), Format(b), StringComparison.Ordinal);

    /// <summary>The exact value as text for a backup; <see cref="Parse"/> turns it back.</summary>
    public static string? Store(object? value) => value switch
    {
        null => null,
        string[] list => JsonSerializer.Serialize(list),
        byte[] bytes => Convert.ToHexString(bytes),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    /// <exception cref="FormatException">The text is not a value of this type.</exception>
    public static object Parse(RegistryValueType type, string text)
    {
        try
        {
            return type switch
            {
                RegistryValueType.DWord => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture),
                RegistryValueType.QWord => long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture),
                RegistryValueType.Binary => Convert.FromHexString(text),
                RegistryValueType.MultiString => JsonSerializer.Deserialize<string[]>(text) ?? [],
                _ => text,
            };
        }
        catch (Exception ex) when (ex is OverflowException or JsonException)
        {
            throw new FormatException($"“{text}” is not a {type} value.", ex);
        }
    }
}
