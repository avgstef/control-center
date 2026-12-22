using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using avgstef.Core.Configuration;
using avgstef.Core.Gaming;
using avgstef.Modules.Gaming;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace avgstef.App.Services;

/// <summary>
/// Real pictures and a short silent video for every game. Order: a clip the user chose or recorded, then what the
/// launcher already keeps on this PC, then the publisher's own material from Steam's public store page. Downloads are
/// cached next to the settings, happen only for games in the library and stop when the option is off in Settings.
/// </summary>
public sealed class FootageService : ObservableObject
{
    private const double LoopSeconds = 18;
    private const int MaxHeight = 1080;
    private const long CacheLimit = 300L * 1024 * 1024;
    private static readonly string[] AllowedHosts = [".steamstatic.com", ".steampowered.com", ".epicgames.com", ".unrealengine.com"];
    private static readonly string[] VideoTypes = [".mp4", ".wmv", ".mov", ".m4v"];

    /// <summary>Games sold elsewhere whose Steam page still exists but no longer shows up in Steam's search.</summary>
    private static readonly Dictionary<string, string> Unlisted = new() { ["Rocket League"] = "252950", ["Fall Guys"] = "1097150" };

    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private readonly GamingConfigStore _config;
    private readonly ILogger<FootageService> _logger;
    private readonly string _folder;
    private readonly SemaphoreSlim _slots = new(2);
    private readonly ConcurrentDictionary<string, Task<GameMedia>> _pictures = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<GameMedia>> _videos = new(StringComparer.OrdinalIgnoreCase);
    private GameMedia _backdrop = GameMedia.Empty;

    public FootageService(HttpClient http, IAppPaths paths, ISettingsService settings, GamingConfigStore config, ILogger<FootageService> logger)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentNullException.ThrowIfNull(paths);
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _folder = Path.Combine(paths.ConfigurationDirectory, "footage");
    }

    /// <summary>The media of the game chosen last, for previews on other pages.</summary>
    public GameMedia Backdrop { get => _backdrop; set => SetProperty(ref _backdrop, value); }

    /// <summary>Cover and wide picture. Safe to call for every game in the library.</summary>
    public Task<GameMedia> PicturesAsync(GameInfo game) => Remember(_pictures, game, video: false);

    /// <summary>Pictures plus the video loop. Called only for the game on screen.</summary>
    public Task<GameMedia> VideoAsync(GameInfo game) => Remember(_videos, game, video: true);

    /// <summary>Uses a video from this PC for the game, or null to go back to the automatic choice.</summary>
    public void Choose(GameInfo game, string? path)
    {
        ArgumentNullException.ThrowIfNull(game);
        var config = _config.Current;
        config.Clips.Remove(game.Id);
        if (path is not null)
        {
            config.Clips[game.Id] = path;
        }

        _config.Save(config);
        _videos.TryRemove(game.Id, out _);
    }

    private Task<GameMedia> Remember(ConcurrentDictionary<string, Task<GameMedia>> known, GameInfo game, bool video)
    {
        ArgumentNullException.ThrowIfNull(game);
        var task = known.GetOrAdd(game.Id, _ => Task.Run(() => LoadAsync(game, video)));
        if (task.IsCompletedSuccessfully && video && task.Result.Video is null && _settings.Current.ShowGameFootage)
        {
            // Nothing found last time, perhaps because there was no connection: allow another try next time.
            known.TryRemove(game.Id, out _);
        }

        return task;
    }

    private async Task<GameMedia> LoadAsync(GameInfo game, bool video)
    {
        var local = new GameMedia(game.ArtPath, game.HeroPath, null, FootageSource.None);
        try
        {
            if (video)
            {
                // The pictures come first, so both never write the same files at the same time.
                await PicturesAsync(game);
            }

            var cache = Path.Combine(_folder, SafeName(game.Id));
            var media = local with { Cover = local.Cover ?? Existing(cache, "cover.jpg"), Hero = Existing(cache, "hero.jpg") ?? local.Hero };
            var clip = video ? OwnClip(game) : null;
            if (clip is not null)
            {
                media = media with { Video = clip, Source = FootageSource.OwnClip };
            }
            else if (video && Existing(cache, "loop.mp4") is { } loop)
            {
                media = media with { Video = loop, Source = FootageSource.Trailer };
            }

            var complete = media.Cover is not null && media.Hero is not null && (!video || media.Video is not null);
            if (complete || !_settings.Current.ShowGameFootage)
            {
                return media;
            }

            await _slots.WaitAsync();
            try
            {
                Directory.CreateDirectory(cache);
                return await FromStoreAsync(game, media, cache, video && media.Video is null);
            }
            finally
            {
                _slots.Release();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            _logger.LogInformation("No store pictures for {Game}: {Reason}", game.Name, ex.Message);
            return local with { Video = video ? OwnClip(game) : null };
        }
    }

    // ------------------------------------------------------------------ Steam and Epic

    private async Task<GameMedia> FromStoreAsync(GameInfo game, GameMedia media, string cache, bool video)
    {
        var epic = media.Cover is null || media.Hero is null ? EpicPictures(game) : (null, null);
        if (media.Cover is null && epic.Cover is { } tall)
        {
            media = media with { Cover = await SaveAsync(tall, Path.Combine(cache, "cover.jpg")) };
        }

        if (media.Hero is null && epic.Hero is { } wide)
        {
            media = media with { Hero = await SaveAsync(wide, Path.Combine(cache, "hero.jpg")) };
        }

        if (await SteamIdAsync(game, cache) is not { } id)
        {
            return media;
        }

        using var page = JsonDocument.Parse(await TextAsync(new Uri($"https://store.steampowered.com/api/appdetails?appids={id}&filters=basic,screenshots,movies&l=english")));
        if (!page.RootElement.TryGetProperty(id, out var app) || !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return media;
        }

        if (media.Cover is null)
        {
            var cover = await SaveAsync(new Uri($"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/library_600x900.jpg"), Path.Combine(cache, "cover.jpg"))
                ?? (Text(data, "header_image") is { } header ? await SaveAsync(new Uri(header), Path.Combine(cache, "cover.jpg")) : null);
            media = media with { Cover = cover };
        }

        if (Existing(cache, "hero.jpg") is null && data.TryGetProperty("screenshots", out var shots) && shots.ValueKind == JsonValueKind.Array && shots.GetArrayLength() > 0
            && Text(shots[0], "path_full") is { } shot)
        {
            media = media with { Hero = await SaveAsync(new Uri(shot), Path.Combine(cache, "hero.jpg")) ?? media.Hero };
        }

        if (video && data.TryGetProperty("movies", out var movies) && movies.ValueKind == JsonValueKind.Array)
        {
            var list = movies.EnumerateArray().Where(m => Text(m, "hls_h264") is not null).ToList();
            var best = TrailerPicker.BestIndex(list.Select(m => Text(m, "name") ?? string.Empty).ToList());
            if (best >= 0)
            {
                var loop = await SaveLoopAsync(new Uri(Text(list[best], "hls_h264")!), Path.Combine(cache, "loop.mp4"));
                media = media with { Video = loop, Source = loop is null ? FootageSource.None : FootageSource.Trailer };
                Prune();
            }
        }

        return media;
    }

    /// <summary>Steam games carry their number; others are looked up by exact name and remembered.</summary>
    private async Task<string?> SteamIdAsync(GameInfo game, string cache)
    {
        if (game.Id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
        {
            return game.Id["steam:".Length..].All(char.IsAsciiDigit) ? game.Id["steam:".Length..] : null;
        }

        if (Unlisted.FirstOrDefault(u => TrailerPicker.SameGame(u.Key, game.Name)).Value is { } unlisted)
        {
            return unlisted;
        }

        var note = Path.Combine(cache, "steam.txt");
        if (File.Exists(note))
        {
            var known = (await File.ReadAllTextAsync(note)).Trim();
            return known.Length > 0 && known.All(char.IsAsciiDigit) ? known : null;
        }

        using var search = JsonDocument.Parse(await TextAsync(new Uri($"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(game.Name)}&l=english&cc=us")));
        string? id = null;
        if (search.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (Text(item, "name") is { } name && TrailerPicker.SameGame(name, game.Name) && item.TryGetProperty("id", out var number) && number.TryGetInt64(out var value))
                {
                    id = value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
            }
        }

        await File.WriteAllTextAsync(note, id ?? "none");
        return id;
    }

    /// <summary>The pictures the Epic launcher itself shows, from the launcher's own catalog file.</summary>
    private static (Uri? Cover, Uri? Hero) EpicPictures(GameInfo game)
    {
        if (game.Launcher != GameLauncher.Epic || game.LaunchUri is not { } link)
        {
            return (null, null);
        }

        var parts = Uri.UnescapeDataString(link.Split('?')[0].Split("apps/").Last()).Split(':');
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Catalog", "catcache.bin");
        if (parts.Length < 2 || !File.Exists(file))
        {
            return (null, null);
        }

        using var catalog = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(file))));
        foreach (var item in catalog.RootElement.EnumerateArray())
        {
            if (Text(item, "id") == parts[1] && item.TryGetProperty("keyImages", out var images) && images.ValueKind == JsonValueKind.Array)
            {
                Uri? Find(params string[] types)
                    => images.EnumerateArray().Where(i => types.Contains(Text(i, "type"))).Select(i => Text(i, "url")).FirstOrDefault(u => u is not null) is { } url ? new Uri(url) : null;
                return (Find("DieselGameBoxTall", "OfferImageTall"), Find("DieselGameBox", "OfferImageWide"));
            }
        }

        return (null, null);
    }

    private async Task<string?> SaveLoopAsync(Uri master, string path)
    {
        var variant = HlsPlaylist.Pick(HlsPlaylist.ParseMaster(await TextAsync(master)), MaxHeight);
        if (variant is null)
        {
            return null;
        }

        var playlist = new Uri(master, variant.Uri);
        var media = HlsPlaylist.ParseMedia(await TextAsync(playlist));
        var parts = HlsPlaylist.PickLoop(media, LoopSeconds);
        if (media.InitUri is null || parts.Count == 0)
        {
            return null;
        }

        using var whole = new MemoryStream();
        foreach (var part in parts.Prepend(media.InitUri))
        {
            var bytes = await BytesAsync(new Uri(playlist, part));
            whole.Write(bytes);
        }

        var file = whole.ToArray();
        Mp4Fragments.StartAtZero(file);
        await WriteAsync(path, file);
        return path;
    }

    // ------------------------------------------------------------------ The user's own recordings

    /// <summary>A clip chosen by the user, or the newest recording that Game Bar, NVIDIA or AMD saved under the game's name.</summary>
    private string? OwnClip(GameInfo game)
    {
        if (_config.Current.Clips.TryGetValue(game.Id, out var chosen) && File.Exists(chosen))
        {
            return chosen;
        }

        try
        {
            var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            var plain = string.Concat(game.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            var inFolder = new[] { videos, Path.Combine(videos, "NVIDIA"), Path.Combine(videos, "Radeon ReLive") }
                .Select(f => Path.Combine(f, plain)).Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f));
            var captures = Path.Combine(videos, "Captures");
            var fromGameBar = Directory.Exists(captures) ? Directory.EnumerateFiles(captures, plain + "*") : [];
            return inFolder.Concat(fromGameBar)
                .Where(f => VideoTypes.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Small helpers

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? Existing(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? path : null;
    }

    private static string SafeName(string id) => string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_'))[..Math.Min(id.Length, 80)];

    private async Task<string> TextAsync(Uri uri) => await _http.GetStringAsync(Checked(uri));

    private async Task<byte[]> BytesAsync(Uri uri) => await _http.GetByteArrayAsync(Checked(uri));

    /// <summary>Store pages decide the addresses, so only the stores' own secure hosts are contacted.</summary>
    private static Uri Checked(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && AllowedHosts.Any(h => uri.Host.EndsWith(h, StringComparison.OrdinalIgnoreCase))
            ? uri
            : throw new InvalidOperationException($"{uri.Host} is not a store address.");

    private async Task<string?> SaveAsync(Uri uri, string path)
    {
        using var response = await _http.GetAsync(Checked(uri));
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        await WriteAsync(path, await response.Content.ReadAsByteArrayAsync());
        return path;
    }

    private static async Task WriteAsync(string path, byte[] bytes)
    {
        var temporary = path + ".part";
        await File.WriteAllBytesAsync(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Keeps the cache small: the loops that were not used for the longest time go first.</summary>
    private void Prune()
    {
        var loops = new DirectoryInfo(_folder).EnumerateFiles("loop.mp4", SearchOption.AllDirectories).OrderByDescending(f => f.LastAccessTimeUtc).ToList();
        long total = 0;
        foreach (var loop in loops)
        {
            total += loop.Length;
            if (total > CacheLimit)
            {
                try
                {
                    loop.Delete();
                }
                catch (IOException)
                {
                    // In use right now; it goes next time.
                }
            }
        }
    }
}
