using System.Globalization;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using avgstef.Core.Gaming;
using avgstef.Core.Optimization;
using Microsoft.Extensions.Logging;

namespace avgstef.Modules.Gaming;

/// <summary>
/// Finds installed games by reading each launcher's own files and registry entries (read-only). A launcher that is
/// missing or has damaged files is skipped; the others still load. Folders and drives are passed in so the scanner
/// can be tested without a real PC.
/// </summary>
public sealed class GameLibraryScanner : IGameLibraryScanner
{
    private const string SteamToolsAppId = "228980";
    private static readonly string[] SteamToolNames = ["Steamworks Common Redistributables", "Proton", "Steam Linux Runtime", "SteamVR"];

    private readonly IRegistryAccess _registry;
    private readonly ILogger<GameLibraryScanner> _logger;
    private readonly GameScanLocations _locations;

    public GameLibraryScanner(IRegistryAccess registry, ILogger<GameLibraryScanner> logger, GameScanLocations? locations = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _locations = locations ?? GameScanLocations.ForThisPc();
    }

    public Task<IReadOnlyList<GameInfo>> ScanAsync(IReadOnlyList<CustomGame> custom, CancellationToken cancellationToken = default)
        => Task.Run(() => Scan(custom ?? [], cancellationToken), cancellationToken);

    internal IReadOnlyList<GameInfo> Scan(IReadOnlyList<CustomGame> custom, CancellationToken cancellationToken)
    {
        var all = new List<GameInfo>();
        foreach (var (name, source) in new (string, Func<IEnumerable<GameInfo>>)[]
                 {
                     ("Steam", ScanSteam), ("Epic", ScanEpic), ("GOG", ScanGog), ("Xbox", ScanXbox), ("Ubisoft", ScanUbisoft),
                     ("Uninstall entries", ScanUninstallEntries),
                 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                all.AddRange(source());
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                _logger.LogWarning(ex, "Could not read {Launcher} games", name);
            }
        }

        all.AddRange(custom
            .Where(c => !string.IsNullOrWhiteSpace(c.ExecutablePath))
            .Select(c => new GameInfo(
                "custom:" + c.ExecutablePath.ToLowerInvariant(),
                string.IsNullOrWhiteSpace(c.Name) ? Path.GetFileNameWithoutExtension(c.ExecutablePath) : c.Name,
                GameLauncher.Custom,
                Path.GetDirectoryName(c.ExecutablePath) ?? c.ExecutablePath,
                c.ExecutablePath,
                null,
                null,
                null)));

        // The same folder can be listed by two sources (for example an EA game bought on Steam): keep the first.
        return all
            .GroupBy(g => NormalizeFolder(g.InstallPath), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .GroupBy(g => g.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // ------------------------------------------------------------------ Steam

    internal IEnumerable<GameInfo> ScanSteam()
    {
        var steam = FindSteamFolder();
        if (steam is null)
        {
            return [];
        }

        var libraries = new List<string> { steam };
        var libraryFile = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(libraryFile))
        {
            var root = VdfParser.Parse(File.ReadAllText(libraryFile));
            var folders = root["libraryfolders"] ?? root["LibraryFolders"];
            foreach (var (_, node) in folders?.Children ?? [])
            {
                var path = node.Text("path") ?? node.Value; // old format: "1" "D:\\Games"
                if (!string.IsNullOrWhiteSpace(path))
                {
                    libraries.Add(path.Replace('/', '\\'));
                }
            }
        }

        var games = new List<GameInfo>();
        foreach (var library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(apps))
            {
                continue;
            }

            foreach (var manifest in SafeFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    if (ParseSteamManifest(File.ReadAllText(manifest), library, steam) is { } game)
                    {
                        games.Add(game);
                    }
                }
                catch (Exception ex) when (IsReadError(ex))
                {
                    _logger.LogDebug(ex, "Skipped Steam manifest {File}", manifest);
                }
            }
        }

        return games;
    }

    internal static GameInfo? ParseSteamManifest(string text, string library, string steamFolder)
    {
        var state = VdfParser.Parse(text)["AppState"];
        var appId = state?.Text("appid");
        var name = state?.Text("name");
        var installDir = state?.Text("installdir");
        if (state is null || string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(installDir)
            || appId == SteamToolsAppId || SteamToolNames.Any(t => name.StartsWith(t, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        // StateFlags bit 4 = fully installed (it stays set while an update downloads).
        if (int.TryParse(state.Text("StateFlags"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags) && (flags & 4) == 0)
        {
            return null;
        }

        var folder = Path.Combine(library, "steamapps", "common", installDir);
        long? size = long.TryParse(state.Text("SizeOnDisk"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) && bytes > 0 ? bytes : null;
        return new GameInfo(
            "steam:" + appId,
            name,
            GameLauncher.Steam,
            folder,
            ExecutableGuess.Pick(folder, name),
            size,
            $"steam://rungameid/{appId}",
            $"https://store.steampowered.com/app/{appId}",
            FindSteamArt(steamFolder, appId),
            FindSteamHero(steamFolder, appId),
            FindSteamLogo(steamFolder, appId));
    }

    private string? FindSteamFolder()
    {
        foreach (var (hive, key, value) in new[]
                 {
                     (RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                     (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                     (RegistryHive.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
                 })
        {
            if (ReadString(hive, key, value) is { } path)
            {
                var folder = path.Replace('/', '\\');
                if (Directory.Exists(folder))
                {
                    return folder;
                }
            }
        }

        return null;
    }

    /// <summary>The wide picture Steam shows at the top of a game's library page.</summary>
    internal static string? FindSteamHero(string steamFolder, string appId) => FindSteamPicture(steamFolder, appId, "library_hero.jpg");

    /// <summary>The game's title as Steam draws it over the wide picture.</summary>
    internal static string? FindSteamLogo(string steamFolder, string appId) => FindSteamPicture(steamFolder, appId, "logo.png");

    private static string? FindSteamPicture(string steamFolder, string appId, string name)
    {
        var cache = Path.Combine(steamFolder, "appcache", "librarycache");
        var flat = Path.Combine(cache, $"{appId}_{name}");
        if (File.Exists(flat))
        {
            return flat;
        }

        try
        {
            var folder = Path.Combine(cache, appId);
            return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, name, SearchOption.AllDirectories).FirstOrDefault() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string? FindSteamArt(string steamFolder, string appId)
    {
        var cache = Path.Combine(steamFolder, "appcache", "librarycache");
        if (!Directory.Exists(cache))
        {
            return null;
        }

        string[] flat = [$"{appId}_library_600x900.jpg", $"{appId}_header.jpg", $"{appId}_library_hero.jpg"];
        foreach (var name in flat)
        {
            var path = Path.Combine(cache, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        // Newer Steam clients keep each game's images in its own folder.
        var folder = Path.Combine(cache, appId);
        if (!Directory.Exists(folder))
        {
            return null;
        }

        string[] preferred = ["library_600x900.jpg", "library_capsule.jpg", "header.jpg", "library_header.jpg"];
        try
        {
            var files = Directory.EnumerateFiles(folder, "*.jpg", SearchOption.AllDirectories).Take(200).ToList();
            foreach (var name in preferred)
            {
                var match = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    return match;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    // ------------------------------------------------------------------ Epic Games

    internal IEnumerable<GameInfo> ScanEpic()
    {
        var games = new List<GameInfo>();
        foreach (var file in SafeFiles(Path.Combine(_locations.ProgramData, "Epic", "EpicGamesLauncher", "Data", "Manifests"), "*.item"))
        {
            try
            {
                if (ParseEpicManifest(File.ReadAllText(file)) is { } game)
                {
                    games.Add(game);
                }
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                _logger.LogDebug(ex, "Skipped Epic manifest {File}", file);
            }
        }

        // The launcher's own list can be missing, for example after a cleanup or a reinstall. Every game folder still has
        // a build record, so those games are found as well.
        var known = games.Select(g => NormalizeFolder(g.InstallPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        games.AddRange(EpicFolders().Where(f => !known.Contains(NormalizeFolder(f))).Select(ReadEpicFolder).OfType<GameInfo>());
        return games;
    }

    private static readonly string[] EpicPlaces = [@"Program Files\Epic Games", @"Program Files (x86)\Epic Games", "Epic Games", "EpicGames", @"Games\Epic Games", "Games"];

    private IEnumerable<string> EpicFolders()
        => _locations.Drives.SelectMany(d => EpicPlaces.Select(p => Path.Combine(d, p))).SelectMany(SafeDirectories).Where(f => Directory.Exists(Path.Combine(f, ".egstore")));

    private GameInfo? ReadEpicFolder(string folder)
    {
        foreach (var file in SafeFiles(Path.Combine(folder, ".egstore"), "*.manifest").OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try
            {
                using var stream = File.OpenRead(file);
                if (EpicBuildRecord.Read(stream) is { } record && EpicBuildRecord.Describe(record, folder) is var (app, name) && app is not null)
                {
                    var program = string.IsNullOrWhiteSpace(record.LaunchExe) ? null : Path.Combine(folder, record.LaunchExe.Replace('/', '\\'));
                    var game = ExecutableGuess.Pick(folder, name) ?? (File.Exists(program) ? program : null);
                    return new GameInfo("epic:" + app, name, GameLauncher.Epic, folder, game, null, $"com.epicgames.launcher://apps/{Uri.EscapeDataString(app)}?action=launch&silent=true", null);
                }
            }
            catch (Exception ex) when (IsReadError(ex) || ex is InvalidDataException)
            {
                _logger.LogDebug(ex, "Skipped Epic build record {File}", file);
            }
        }

        return null;
    }

    internal static GameInfo? ParseEpicManifest(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        string? Str(string name) => root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

        var name = Str("DisplayName");
        var location = Str("InstallLocation");
        var appName = Str("AppName");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(location) || string.IsNullOrWhiteSpace(appName))
        {
            return null;
        }

        if (root.TryGetProperty("bIsIncompleteInstall", out var incomplete) && incomplete.ValueKind == JsonValueKind.True)
        {
            return null;
        }

        // DLC and add-ons have a different main game.
        if (Str("MainGameAppName") is { Length: > 0 } main && !string.Equals(main, appName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (root.TryGetProperty("AppCategories", out var categories) && categories.ValueKind == JsonValueKind.Array
            && !categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && string.Equals(c.GetString(), "games", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var exe = Str("LaunchExecutable") is { Length: > 0 } relative ? Path.Combine(location, relative.Replace('/', '\\')) : null;
        long? size = root.TryGetProperty("InstallSize", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var bytes) && bytes > 0 ? bytes : null;
        var ns = Str("CatalogNamespace");
        var item = Str("CatalogItemId");
        var launch = ns is not null && item is not null
            ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(appName)}?action=launch&silent=true"
            : null;
        return new GameInfo("epic:" + appName, name, GameLauncher.Epic, location, exe, size, launch, null);
    }

    // ------------------------------------------------------------------ GOG

    internal IEnumerable<GameInfo> ScanGog()
    {
        const string Root = @"SOFTWARE\WOW6432Node\GOG.com\Games";
        var games = new List<GameInfo>();
        foreach (var id in SafeSubKeys(RegistryHive.LocalMachine, Root))
        {
            var key = $@"{Root}\{id}";
            var name = ReadString(RegistryHive.LocalMachine, key, "gameName");
            var path = ReadString(RegistryHive.LocalMachine, key, "path");
            var exe = ReadString(RegistryHive.LocalMachine, key, "exe");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            // GOG's own entries include DLC listed with a dependsOn value.
            if (!string.IsNullOrWhiteSpace(ReadString(RegistryHive.LocalMachine, key, "dependsOn")))
            {
                continue;
            }

            var icon = Path.Combine(path, $"goggame-{id}.ico");
            games.Add(new GameInfo("gog:" + id, name, GameLauncher.Gog, path, File.Exists(exe ?? string.Empty) ? exe : ExecutableGuess.Pick(path, name), null, null,
                $"https://www.gog.com/game/{Uri.EscapeDataString(name.ToLowerInvariant().Replace(' ', '_'))}", File.Exists(icon) ? icon : null));
        }

        return games;
    }

    // ------------------------------------------------------------------ Xbox / Game Pass

    internal IEnumerable<GameInfo> ScanXbox()
    {
        var games = new List<GameInfo>();
        foreach (var drive in _locations.Drives)
        {
            foreach (var root in XboxRoots(drive))
            {
                foreach (var gameFolder in SafeDirectories(root))
                {
                    var config = Path.Combine(gameFolder, "Content", "MicrosoftGame.config");
                    if (!File.Exists(config))
                    {
                        continue;
                    }

                    try
                    {
                        if (ParseXboxConfig(File.ReadAllText(config), gameFolder) is { } game)
                        {
                            games.Add(game);
                        }
                    }
                    catch (Exception ex) when (IsReadError(ex))
                    {
                        _logger.LogDebug(ex, "Skipped Xbox game config {File}", config);
                    }
                }
            }
        }

        return games;
    }

    /// <summary>The Xbox app records its install folders in a ".GamingRoot" file at the root of each drive.</summary>
    internal static IEnumerable<string> XboxRoots(string drive)
    {
        var roots = new List<string>();
        var marker = Path.Combine(drive, ".GamingRoot");
        if (File.Exists(marker))
        {
            try
            {
                roots.AddRange(ParseGamingRoot(File.ReadAllBytes(marker)).Select(p => Path.Combine(drive, p.TrimStart('\\'))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fall back to the default folder below.
            }
        }

        roots.Add(Path.Combine(drive, "XboxGames"));
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
    }

    /// <summary>".GamingRoot": "RGBX", a 32-bit count, then null-terminated UTF-16 folder paths relative to the drive.</summary>
    internal static IReadOnlyList<string> ParseGamingRoot(byte[] data)
    {
        if (data.Length < 10 || data[0] != 'R' || data[1] != 'G' || data[2] != 'B' || data[3] != 'X')
        {
            return [];
        }

        var text = Encoding.Unicode.GetString(data, 8, (data.Length - 8) & ~1);
        return text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => p.Length is > 0 and < 200 && p.IndexOfAny(Path.GetInvalidPathChars()) < 0 && !p.Contains("..", StringComparison.Ordinal))
            .ToList();
    }

    internal static GameInfo? ParseXboxConfig(string xml, string gameFolder)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var doc = XDocument.Load(reader);
        var game = doc.Root;
        if (game is null)
        {
            return null;
        }

        XElement? Find(string name) => game.Descendants().FirstOrDefault(e => e.Name.LocalName == name);
        var identity = Find("Identity")?.Attribute("Name")?.Value;
        var visuals = Find("ShellVisuals");
        var displayName = visuals?.Attribute("DefaultDisplayName")?.Value;
        if (string.IsNullOrWhiteSpace(displayName) || displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
        {
            displayName = Path.GetFileName(gameFolder.TrimEnd('\\'));
        }

        var content = Path.Combine(gameFolder, "Content");
        var executable = game.Descendants().FirstOrDefault(e => e.Name.LocalName == "Executable")?.Attribute("Name")?.Value;
        var exePath = !string.IsNullOrWhiteSpace(executable) && !executable.Contains("..", StringComparison.Ordinal) ? Path.Combine(content, executable) : null;
        var storeId = Find("StoreId")?.Value?.Trim();
        var logo = visuals?.Attribute("Square150x150Logo")?.Value ?? visuals?.Attribute("StoreLogo")?.Value;
        var logoPath = !string.IsNullOrWhiteSpace(logo) && !logo.Contains("..", StringComparison.Ordinal) ? Path.Combine(content, logo) : null;
        var launch = string.IsNullOrWhiteSpace(storeId) ? null : $"msxbox://game/?productId={Uri.EscapeDataString(storeId)}";
        var store = string.IsNullOrWhiteSpace(storeId) ? null : $"https://www.xbox.com/games/store/p/{Uri.EscapeDataString(storeId)}";
        return new GameInfo("xbox:" + (identity ?? displayName), displayName, GameLauncher.Xbox, gameFolder, exePath, null, launch, store,
            logoPath is not null && File.Exists(logoPath) ? logoPath : null);
    }

    // ------------------------------------------------------------------ Ubisoft Connect

    internal IEnumerable<GameInfo> ScanUbisoft()
    {
        const string Root = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";
        var games = new List<GameInfo>();
        foreach (var id in SafeSubKeys(RegistryHive.LocalMachine, Root))
        {
            var folder = ReadString(RegistryHive.LocalMachine, $@"{Root}\{id}", "InstallDir")?.Replace('/', '\\').TrimEnd('\\');
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                continue;
            }

            var name = ReadString(RegistryHive.LocalMachine, $@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Uplay Install {id}", "DisplayName")
                       ?? Path.GetFileName(folder);
            games.Add(new GameInfo("ubisoft:" + id, name, GameLauncher.Ubisoft, folder, ExecutableGuess.Pick(folder, name), null, $"uplay://launch/{id}/0", null));
        }

        return games;
    }

    // ------------------------------------------------------------------ Battle.net, EA app and Riot (Windows' list of installed programs)

    private static readonly (string Publisher, GameLauncher Launcher, string[] Excluded)[] UninstallPublishers =
    [
        ("Blizzard Entertainment", GameLauncher.BattleNet, ["Battle.net"]),
        ("Electronic Arts", GameLauncher.EA, ["EA app", "Origin", "EA Desktop"]),
        ("Riot Games", GameLauncher.Riot, ["Riot Client", "Riot Vanguard"]),
        ("Roblox Corporation", GameLauncher.Roblox, ["Roblox Studio"]),
    ];

    internal IEnumerable<GameInfo> ScanUninstallEntries()
    {
        var games = new List<GameInfo>();
        foreach (var (hive, root) in new[]
                 {
                     (RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                     (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                     (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
                 })
        {
            foreach (var id in SafeSubKeys(hive, root))
            {
                var key = $@"{root}\{id}";
                var publisher = ReadString(hive, key, "Publisher");
                var name = ReadString(hive, key, "DisplayName");
                if (publisher is null || string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var match = UninstallPublishers.FirstOrDefault(p => publisher.StartsWith(p.Publisher, StringComparison.OrdinalIgnoreCase));
                if (match.Publisher is null || match.Excluded.Any(x => name.StartsWith(x, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (match.Launcher == GameLauncher.Roblox)
                {
                    name = "Roblox";
                }

                var icon = CleanIconPath(ReadString(hive, key, "DisplayIcon"));
                var folder = ReadString(hive, key, "InstallLocation")?.Trim('"').TrimEnd('\\');
                if (string.IsNullOrWhiteSpace(folder) && icon is not null)
                {
                    folder = Path.GetDirectoryName(icon);
                }

                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                {
                    continue;
                }

                var exe = icon is not null && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon)
                          && !ExecutableGuess.IsSkippedName(Path.GetFileName(icon))
                          && icon.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                    ? icon
                    : ExecutableGuess.Pick(folder, name);
                long? size = _registry.Read(hive, key, "EstimatedSize").Value is int kb && kb > 0 ? kb * 1024L : null;
                games.Add(new GameInfo($"{match.Launcher.ToString().ToLowerInvariant()}:{id}", name, match.Launcher, folder, exe, size, null, null));
            }
        }

        return games;
    }

    /// <summary>"\"C:\\Games\\x.exe\",0" → "C:\\Games\\x.exe".</summary>
    internal static string? CleanIconPath(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return null;
        }

        var text = icon.Trim();
        var comma = text.LastIndexOf(',');
        if (comma > 0 && int.TryParse(text[(comma + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            text = text[..comma];
        }

        return Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
    }

    // ------------------------------------------------------------------ Helpers

    private string? ReadString(RegistryHive hive, string key, string value)
    {
        try
        {
            return _registry.Read(hive, key, value).Value is string s && !string.IsNullOrWhiteSpace(s) ? Environment.ExpandEnvironmentVariables(s) : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return null;
        }
    }

    private IReadOnlyList<string> SafeSubKeys(RegistryHive hive, string key)
    {
        try
        {
            return _registry.GetSubKeyNames(hive, key);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeFiles(string folder, string pattern)
    {
        try
        {
            return Directory.GetFiles(folder, pattern);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.GetDirectories(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string NormalizeFolder(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static bool IsReadError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or SecurityException or JsonException or XmlException or FormatException or ArgumentException;
}

/// <summary>Folders the scanner looks in; replaceable for tests.</summary>
public sealed record GameScanLocations(string ProgramData, IReadOnlyList<string> Drives)
{
    public static GameScanLocations ForThisPc()
    {
        IReadOnlyList<string> drives;
        try
        {
            drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName).ToList();
        }
        catch (IOException)
        {
            drives = [];
        }

        return new GameScanLocations(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), drives);
    }
}
