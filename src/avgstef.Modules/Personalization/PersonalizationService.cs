using System.Text;
using System.Text.Json;
using avgstef.Core.Configuration;
using avgstef.Core.Optimization;
using avgstef.Core.Personalization;
using avgstef.Core.SystemInfo;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Personalization;

/// <summary>One option that was changed, for the list of changes.</summary>
/// <param name="Before">The choice from before, or null when Windows had a value that belongs to none.</param>
public sealed record LookChange(string OptionId, string Title, string? Before, string After, string BeforeText, string AfterText);

/// <summary>
/// Reads and changes the Windows appearance options in <see cref="WindowsOptionCatalog"/>, and manages profiles.
/// Every change is read back to verify it, an option that fails is put back the way it was, and the state before each
/// change is saved so "Undo last change" can restore it.
/// </summary>
public sealed class PersonalizationService
{
    /// <summary>Raised for every option that was changed and checked. On the thread that did it.</summary>
    public event EventHandler<LookChange>? Changed;

    public const string ProfileFormat = "avgstef.personalization";
    public const int ProfileSchemaVersion = 1;
    public const int MaxProfileBytes = 64 * 1024;
    public const int MaxProfileNameLength = 60;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly IRegistryAccess _registry;
    private readonly IWallpaperService _wallpaper;
    private readonly ISettingsBroadcaster _broadcaster;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IAppPaths _paths;
    private readonly TimeProvider _time;
    private readonly ILogger<PersonalizationService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<WindowsOption>? _options;

    public PersonalizationService(
        IRegistryAccess registry,
        IWallpaperService wallpaper,
        ISettingsBroadcaster broadcaster,
        ISystemInfoProvider systemInfo,
        IAppPaths paths,
        TimeProvider time,
        ILogger<PersonalizationService> logger)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _wallpaper = wallpaper ?? throw new ArgumentNullException(nameof(wallpaper));
        _broadcaster = broadcaster ?? throw new ArgumentNullException(nameof(broadcaster));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public string ProfileDirectory => Path.Combine(_paths.ApplicationDataDirectory, "profiles");

    private string UndoFilePath => Path.Combine(ProfileDirectory, "_last-change.json");

    /// <summary>The options this version of Windows supports.</summary>
    public IReadOnlyList<WindowsOption> Options
    {
        get
        {
            if (_options is null)
            {
                int build;
                try
                {
                    build = _systemInfo.GetOperatingSystem().BuildNumber;
                }
                catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException)
                {
                    _logger.LogWarning(ex, "Could not read the Windows build; showing options for all versions");
                    build = int.MaxValue;
                }

                _options = WindowsOptionCatalog.All.Where(o => o.MinimumBuild <= build).ToList();
            }

            return _options;
        }
    }

    public IReadOnlyList<PersonalizationProfile> BuiltInProfiles => WindowsOptionCatalog.BuiltInProfiles;

    public bool HasUndo => File.Exists(UndoFilePath);

    // ------------------------------------------------------------------ Reading

    /// <summary>The id of the choice that matches the current registry values, or null when they match none ("custom").</summary>
    public string? ReadCurrent(WindowsOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        foreach (var choice in option.Choices)
        {
            if (choice.Settings.All(s => Matches(s, choice.IsWindowsDefault)))
            {
                return choice.Id;
            }
        }

        return null;
    }

    public IReadOnlyDictionary<string, string> ReadAll()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in Options)
        {
            try
            {
                if (ReadCurrent(option) is { } choice)
                {
                    result[option.Id] = choice;
                }
            }
            catch (Exception ex) when (IsRegistryFailure(ex))
            {
                _logger.LogWarning(ex, "Could not read {Option}", option.Id);
            }
        }

        return result;
    }

    public string? CurrentWallpaper()
    {
        try
        {
            return _wallpaper.GetCurrent();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            _logger.LogWarning(ex, "Could not read the wallpaper");
            return null;
        }
    }

    public PersonalizationProfile CaptureCurrent(string name)
        => new(CleanName(name), ReadAll(), CurrentWallpaper(), _time.GetUtcNow());

    /// <summary>What would change if <paramref name="profile"/> were applied now.</summary>
    public IReadOnlyList<ProfileDifference> Compare(PersonalizationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var differences = new List<ProfileDifference>();
        foreach (var (optionId, choiceId) in profile.Choices)
        {
            var option = Options.FirstOrDefault(o => o.Id == optionId);
            var target = option?.FindChoice(choiceId);
            if (option is null || target is null)
            {
                continue;
            }

            var current = SafeReadCurrent(option);
            if (current != target.Id)
            {
                differences.Add(new ProfileDifference(option.Id, option.Title, option.FindChoice(current)?.Label ?? "Custom", target.Label));
            }
        }

        if (WallpaperFiles.IsAcceptable(profile.Wallpaper)
            && !string.Equals(profile.Wallpaper, CurrentWallpaper(), StringComparison.OrdinalIgnoreCase))
        {
            differences.Add(new ProfileDifference("wallpaper", "Wallpaper", Path.GetFileName(CurrentWallpaper() ?? "None"), Path.GetFileName(profile.Wallpaper!)));
        }

        return differences;
    }

    // ------------------------------------------------------------------ Changing

    public Task<PersonalizationResult> ApplyChoiceAsync(string optionId, string choiceId, CancellationToken cancellationToken = default)
        => ApplyAsync(new Dictionary<string, string> { [optionId] = choiceId }, null, cancellationToken);

    public Task<PersonalizationResult> ApplyProfileAsync(PersonalizationProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return ApplyAsync(profile.Choices, profile.Wallpaper, cancellationToken);
    }

    public Task<PersonalizationResult> SetWallpaperAsync(string path, CancellationToken cancellationToken = default)
        => ApplyAsync(new Dictionary<string, string>(), path, cancellationToken);

    /// <summary>Restores the state saved before the most recent change, then forgets it.</summary>
    public async Task<PersonalizationResult> UndoLastAsync(CancellationToken cancellationToken = default)
    {
        PersonalizationProfile? previous;
        try
        {
            previous = ParseProfile(await File.ReadAllTextAsync(UndoFilePath, cancellationToken).ConfigureAwait(false), [], out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read the undo information");
            return new PersonalizationResult([], ["There is nothing to undo."], false, false);
        }

        if (previous is null)
        {
            TryDelete(UndoFilePath);
            return new PersonalizationResult([], ["The undo information was damaged and has been discarded."], false, false);
        }

        var result = await ApplyAsync(previous.Choices, previous.Wallpaper, cancellationToken, saveUndo: false).ConfigureAwait(false);
        if (result.Succeeded)
        {
            TryDelete(UndoFilePath);
        }

        return result;
    }

    private async Task<PersonalizationResult> ApplyAsync(
        IReadOnlyDictionary<string, string> choices,
        string? wallpaper,
        CancellationToken cancellationToken,
        bool saveUndo = true)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Work out what actually changes.
            var plan = new List<(WindowsOption Option, WindowsOptionChoice Target, string? Before)>();
            var failed = new List<string>();
            foreach (var (optionId, choiceId) in choices)
            {
                var option = Options.FirstOrDefault(o => o.Id == optionId);
                var target = option?.FindChoice(choiceId);
                if (option is null || target is null)
                {
                    continue;
                }

                string? before;
                try
                {
                    before = ReadCurrent(option);
                }
                catch (Exception ex) when (IsRegistryFailure(ex))
                {
                    failed.Add($"{option.Title}: could not read the current value ({ex.Message})");
                    continue;
                }

                if (before != target.Id)
                {
                    plan.Add((option, target, before));
                }
            }

            var currentWallpaper = CurrentWallpaper();
            var changeWallpaper = wallpaper is not null
                && !string.Equals(wallpaper, currentWallpaper, StringComparison.OrdinalIgnoreCase);
            if (changeWallpaper && !WallpaperFiles.IsAcceptable(wallpaper))
            {
                failed.Add($"Wallpaper: '{wallpaper}' is not an existing local JPG, PNG or BMP image.");
                changeWallpaper = false;
            }

            if (plan.Count == 0 && !changeWallpaper)
            {
                return new PersonalizationResult([], failed, false, false);
            }

            if (saveUndo)
            {
                var undoChoices = plan.Where(p => p.Before is not null).ToDictionary(p => p.Option.Id, p => p.Before!);
                var undo = new PersonalizationProfile("Before last change", undoChoices, changeWallpaper ? currentWallpaper : null, _time.GetUtcNow());
                await WriteProfileFileAsync(UndoFilePath, undo, cancellationToken).ConfigureAwait(false);
            }

            var applied = new List<string>();
            var needsRestart = false;
            foreach (var (option, target, before) in plan)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var error = ApplyOne(target);
                if (error is null)
                {
                    applied.Add($"{option.Title}: {target.Label}");
                    Changed?.Invoke(this, new LookChange(option.Id, option.Title, before, target.Id, option.FindChoice(before ?? string.Empty)?.Label ?? "something else", target.Label));
                    needsRestart |= option.Effect == TweakEffect.ExplorerRestart;
                }
                else
                {
                    failed.Add($"{option.Title}: {error}");
                }
            }

            var wallpaperChanged = false;
            if (changeWallpaper)
            {
                var set = _wallpaper.Set(wallpaper!);
                if (set.Succeeded && string.Equals(CurrentWallpaper(), wallpaper, StringComparison.OrdinalIgnoreCase))
                {
                    wallpaperChanged = true;
                    Changed?.Invoke(this, new LookChange("wallpaper", "Wallpaper", currentWallpaper, wallpaper!, Path.GetFileName(currentWallpaper) is { Length: > 0 } old ? old : "none", Path.GetFileName(wallpaper!)));
                }
                else
                {
                    failed.Add("Wallpaper: " + (set.Succeeded ? "Windows did not keep the new wallpaper." : set.Message));
                }
            }

            if (applied.Count > 0)
            {
                try
                {
                    _broadcaster.NotifySettingsChanged();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    _logger.LogWarning(ex, "Could not notify Windows about the change");
                }
            }

            _logger.LogInformation("Personalization applied {Applied} change(s), {Failed} failure(s)", applied.Count, failed.Count);
            return new PersonalizationResult(applied, failed, needsRestart, wallpaperChanged);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Writes one choice and verifies it. On failure, values already written are put back. Returns an error or null.</summary>
    private string? ApplyOne(WindowsOptionChoice target)
    {
        var originals = new List<(OptionSetting Setting, RegistryReadResult Before)>();
        try
        {
            foreach (var setting in target.Settings)
            {
                originals.Add((setting, _registry.Read(RegistryHive.CurrentUser, setting.KeyPath, setting.ValueName)));
                _registry.Write(RegistryHive.CurrentUser, setting.KeyPath, setting.ValueName, RegistryValueType.DWord, setting.Value);
            }

            foreach (var setting in target.Settings)
            {
                var read = _registry.Read(RegistryHive.CurrentUser, setting.KeyPath, setting.ValueName);
                if (!read.ValueExists || !RegistryValueFormat.AreEqual(read.Value, setting.Value))
                {
                    Restore(originals);
                    return "Windows did not keep the new value.";
                }
            }

            return null;
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            _logger.LogWarning(ex, "Applying {Choice} failed", target.Id);
            Restore(originals);
            return ex is UnauthorizedAccessException or System.Security.SecurityException
                ? "Windows protects this setting and refused the change."
                : ex.Message;
        }
    }

    private void Restore(List<(OptionSetting Setting, RegistryReadResult Before)> originals)
    {
        foreach (var (setting, before) in originals)
        {
            try
            {
                if (before.ValueExists && before.Type is { } type && before.Value is not null)
                {
                    _registry.Write(RegistryHive.CurrentUser, setting.KeyPath, setting.ValueName, type, before.Value);
                }
                else if (!before.ValueExists)
                {
                    _registry.DeleteValue(RegistryHive.CurrentUser, setting.KeyPath, setting.ValueName);
                }
            }
            catch (Exception ex) when (IsRegistryFailure(ex))
            {
                _logger.LogError(ex, "Could not put back {Path}", setting.DisplayPath);
            }
        }
    }

    // ------------------------------------------------------------------ Profiles

    public async Task<IReadOnlyList<PersonalizationProfile>> ListSavedAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(ProfileDirectory))
        {
            return [];
        }

        var profiles = new List<PersonalizationProfile>();
        foreach (var file in Directory.EnumerateFiles(ProfileDirectory, "*.json"))
        {
            if (Path.GetFileName(file).StartsWith('_'))
            {
                continue;
            }

            try
            {
                if (new FileInfo(file).Length > MaxProfileBytes)
                {
                    continue;
                }

                var profile = ParseProfile(await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false), [], out _);
                if (profile is not null)
                {
                    profiles.Add(profile);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Skipping unreadable profile {File}", file);
            }
        }

        return profiles.OrderByDescending(p => p.Created).ToList();
    }

    public async Task SaveProfileAsync(PersonalizationProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.IsBuiltIn)
        {
            throw new InvalidOperationException("Built-in profiles cannot be saved.");
        }

        Directory.CreateDirectory(ProfileDirectory);
        await WriteProfileFileAsync(ProfilePath(profile.Name), profile, cancellationToken).ConfigureAwait(false);
    }

    public void DeleteProfile(string name)
    {
        var path = ProfilePath(name);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public Task ExportAsync(PersonalizationProfile profile, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return WriteProfileFileAsync(path, profile with { IsBuiltIn = false }, cancellationToken);
    }

    /// <summary>
    /// Reads a profile file someone else may have written. Only known options and choices are kept; anything else is
    /// reported as a warning and ignored. A profile can never carry commands, so nothing in it is ever executed.
    /// </summary>
    public async Task<ProfileImportResult> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return new ProfileImportResult(null, [], "The file does not exist.");
            }

            if (info.Length > MaxProfileBytes)
            {
                return new ProfileImportResult(null, [], "The file is too large to be an avgstef profile.");
            }

            var warnings = new List<string>();
            var profile = ParseProfile(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), warnings, out var error);
            return profile is null
                ? new ProfileImportResult(null, warnings, error ?? "The file is not a valid avgstef profile.")
                : new ProfileImportResult(profile, warnings, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ProfileImportResult(null, [], "The file could not be read: " + ex.Message);
        }
    }

    /// <summary>Parses and validates profile JSON. Returns null with <paramref name="error"/> set when it is unusable.</summary>
    internal PersonalizationProfile? ParseProfile(string json, List<string> warnings, out string? error)
    {
        error = null;
        if (Encoding.UTF8.GetByteCount(json) > MaxProfileBytes)
        {
            error = "The profile is too large.";
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8, CommentHandling = JsonCommentHandling.Skip });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != ProfileFormat)
            {
                error = "This is not an avgstef personalization profile.";
                return null;
            }

            if (!root.TryGetProperty("schemaVersion", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var schema) || schema < 1 || schema > ProfileSchemaVersion)
            {
                error = "The profile was made by a newer or unknown version of avgstef.";
                return null;
            }

            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? CleanName(n.GetString()) : "Imported profile";
            var created = root.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(c.GetString(), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var when)
                ? when
                : _time.GetUtcNow();

            var choices = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root.TryGetProperty("choices", out var list) && list.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in list.EnumerateObject().Take(200))
                {
                    var option = WindowsOptionCatalog.Find(entry.Name);
                    var choiceId = entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() : null;
                    if (option is null)
                    {
                        warnings.Add($"Ignored unknown option '{Shorten(entry.Name)}'.");
                    }
                    else if (option.FindChoice(choiceId) is null)
                    {
                        warnings.Add($"Ignored an unknown value for {option.Title}.");
                    }
                    else
                    {
                        choices[option.Id] = choiceId!;
                    }
                }
            }

            string? wallpaper = null;
            if (root.TryGetProperty("wallpaper", out var w) && w.ValueKind == JsonValueKind.String)
            {
                var candidate = w.GetString();
                if (WallpaperFiles.IsAcceptable(candidate))
                {
                    wallpaper = candidate;
                }
                else if (!string.IsNullOrWhiteSpace(candidate))
                {
                    warnings.Add("The wallpaper file was not found on this PC and will be skipped.");
                }
            }

            var description = root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? Shorten(d.GetString() ?? string.Empty, 140) : string.Empty;
            return new PersonalizationProfile(name, choices, wallpaper, created, Description: description);
        }
        catch (JsonException ex)
        {
            error = "The file is not valid JSON: " + ex.Message;
            return null;
        }
    }

    internal static string SerializeProfile(PersonalizationProfile profile)
    {
        var data = new Dictionary<string, object?>
        {
            ["format"] = ProfileFormat,
            ["schemaVersion"] = ProfileSchemaVersion,
            ["name"] = profile.Name,
            ["description"] = profile.Description,
            ["created"] = profile.Created.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["choices"] = profile.Choices,
            ["wallpaper"] = profile.Wallpaper,
        };
        return JsonSerializer.Serialize(data, WriteOptions);
    }

    private static async Task WriteProfileFileAsync(string path, PersonalizationProfile profile, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, SerializeProfile(profile), cancellationToken).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }

    private string ProfilePath(string name)
    {
        var safe = new string(CleanName(name).Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray()).Trim('-');
        return Path.Combine(ProfileDirectory, (safe.Length == 0 ? "profile" : safe) + ".json");
    }

    public static string CleanName(string? name)
    {
        var cleaned = new string((name ?? string.Empty).Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (cleaned.Length > MaxProfileNameLength)
        {
            cleaned = cleaned[..MaxProfileNameLength].TrimEnd();
        }

        return cleaned.Length == 0 ? "My profile" : cleaned;
    }

    private static string Shorten(string text, int max = 40) => text.Length <= max ? text : text[..max] + "…";

    private string? SafeReadCurrent(WindowsOption option)
    {
        try
        {
            return ReadCurrent(option);
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            _logger.LogWarning(ex, "Could not read {Option}", option.Id);
            return null;
        }
    }

    private bool Matches(OptionSetting setting, bool isDefault)
    {
        var read = _registry.Read(RegistryHive.CurrentUser, setting.KeyPath, setting.ValueName);
        return read.ValueExists ? RegistryValueFormat.AreEqual(read.Value, setting.Value) : isDefault;
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete {Path}", path);
        }
    }

    private static bool IsRegistryFailure(Exception ex)
        => ex is UnauthorizedAccessException or System.Security.SecurityException or IOException;
}
