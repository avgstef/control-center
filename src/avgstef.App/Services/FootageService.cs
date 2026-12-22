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
/// launcher already keeps on this PC, then the publisher's own material: the game's Steam page, its website, or its
/// Microsoft Store page. Downloads are cached next to the settings, happen only for games in the library and stop when
/// the option is off in Settings.
/// </summary>
public sealed class FootageService : ObservableObject
{
    private const double LoopSeconds = 18;
    private const int MaxHeight = 1080;
    private const long CacheLimit = 300L * 1024 * 1024;
    private static readonly string[] AllowedHosts = 
    [
        ".steamstatic.com", ".steampowered.com", ".epicgames.com", ".unrealengine.com",
        "displaycatalog.mp.microsoft.com", "store-images.s-microsoft.com", "cdn-dynmedia-1.microsoft.com", ".xboxservices.com",
        "playvalorant.com", "www.leagueoflegends.com", "teamfighttactics.leagueoflegends.com", "cmsassets.rgpub.io", "hearthstone.blizzard.com", "blz-contentstack-assets.akamaized.net", "www.minecraft.net",
    ];
    private static readonly string[] VideoTypes = [".mp4", ".mov", ".m4v", ".mkv", ".webm"];

    /// <summary>Games sold elsewhere whose Steam page still exists but no longer shows up in Steam's search.</summary>
    private static readonly Dictionary<string, string> Unlisted = new() { ["Rocket League"] = "252950", ["Fall Guys"] = "1097150", ["Overwatch 2"] = "2357570", ["Overwatch"] = "2357570", ["PUBG: BATTLEGROUNDS"] = "578080" };

    /// <summary>Games whose own website shows the game better than any store does.</summary>
    private static readonly Dictionary<string, (string Page, string? Marker)> Websites = new()
    {
        ["VALORANT"] = ("https://playvalorant.com/en-us/", null),
        ["League of Legends"] = ("https://www.leagueoflegends.com/en-us/", null),
        ["Hearthstone"] = ("https://hearthstone.blizzard.com/en-us", "PlayFlipModes"),
        ["Minecraft"] = ("https://www.minecraft.net/en-us", "Gameplay-Trailer_MC-OV"),
        ["Teamfight Tactics"] = ("https://teamfighttactics.leagueoflegends.com/en-us/", null),
        ["Minecraft Launcher"] = ("https://www.minecraft.net/en-us", "Gameplay-Trailer_MC-OV"),
    };

    private const long LargestClip = 80L * 1024 * 1024;
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromDays(3);

    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private readonly GamingConfigStore _config;
    private readonly ILogger<FootageService> _logger;
    private readonly string _folder;
    private readonly SemaphoreSlim _slots = new(2);
    private readonly ConcurrentDictionary<string, Task<GameMedia>> _pictures = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<GameMedia>> _videos = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _broken = new(StringComparer.OrdinalIgnoreCase);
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

    /// <summary>Raised when a video turned out not to play, so the page can ask for the next best one.</summary>
    public event EventHandler? Replaced;

    /// <summary>
    /// Leaves out a video that cannot be played. A downloaded one is deleted; the user's own file is only skipped.
    /// </summary>
    public void ReportBroken(string path)
    {
        if (!_broken.TryAdd(path, true))
        {
            return;
        }

        _logger.LogWarning("The video {Video} could not be played", path);
        if (path.StartsWith(_folder, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skipped for this run; the next start tries again.
            }
        }

        _videos.Clear();
        Replaced?.Invoke(this, EventArgs.Empty);
    }

    private Task<GameMedia> Remember(ConcurrentDictionary<string, Task<GameMedia>> known, GameInfo game, bool video)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (known.TryGetValue(game.Id, out var old) && old.IsCompleted
            && (!old.IsCompletedSuccessfully || (video && (old.Result.Video is null || !File.Exists(old.Result.Video)))))
        {
            // Nothing found last time, perhaps because there was no connection, or the file is gone: look again.
            known.TryRemove(game.Id, out _);
        }

        return known.GetOrAdd(game.Id, _ => Task.Run(() => LoadAsync(game, video)));
    }

    private async Task<GameMedia> LoadAsync(GameInfo game, bool video)
    {
        var local = new GameMedia(game.ArtPath, game.HeroPath, null, FootageSource.None, game.LogoPath);
        try
        {
            if (video)
            {
                // The pictures come first, so both never write the same files at the same time.
                await PicturesAsync(game);
            }

            var cache = Path.Combine(_folder, SafeName(game.Id));
            var media = local with { Cover = local.Cover ?? Existing(cache, "cover.jpg"), Hero = Existing(cache, "hero.jpg") ?? local.Hero, Logo = local.Logo ?? Existing(cache, "logo.png") };
            var clip = video ? OwnClip(game) : null;
            if (clip is not null)
            {
                media = media with { Video = clip, Source = FootageSource.OwnClip };
            }
            else if (video && Existing(cache, "loop.mp4") is { } loop && !_broken.ContainsKey(loop))
            {
                media = media with { Video = loop, Source = SourceOf(cache) };
                Touch(loop);
            }

            var complete = media.Cover is not null && media.Hero is not null && (!video || media.Video is not null);
            var asked = Path.Combine(cache, video ? "asked-video-2.txt" : "asked-pictures.txt");
            if (complete || !_settings.Current.ShowGameFootage || DateTime.UtcNow - File.GetLastWriteTimeUtc(asked) < AskAgainAfter)
            {
                return media;
            }

            await _slots.WaitAsync();
            try
            {
                Directory.CreateDirectory(cache);
                return await FromStoresAsync(game, media, cache, video && media.Video is null, asked);
            }
            finally
            {
                _slots.Release();
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogInformation("No store pictures for {Game}: {Reason}", game.Name, ex.Message);
            return local with { Video = video ? OwnClip(game) : null };
        }
    }

    private static bool IsExpected(Exception ex)
        => ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException or ArgumentException;

    // ------------------------------------------------------------------ Stores and websites

    /// <summary>Asks one place after the other until cover, wide picture and video are there. One failing place never stops the next.</summary>
    private async Task<GameMedia> FromStoresAsync(GameInfo game, GameMedia media, string cache, bool video, string asked)
    {
        (string Name, Func<GameMedia, Task<GameMedia>> Ask)[] places =
        [
            ("Epic", m => FromEpicAsync(game, m, cache)),
            ("Steam", m => FromSteamAsync(game, m, cache, video)),
            ("its website", m => video ? FromWebsiteAsync(game, m, cache) : Task.FromResult(m)),
            ("the Microsoft Store", m => FromMicrosoftAsync(game, m, cache, video)),
        ];
        var reachable = true;
        foreach (var (name, ask) in places)
        {
            if (media.Cover is not null && media.Hero is not null && (!video || media.Video is not null))
            {
                break;
            }

            try
            {
                media = await ask(media);
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                reachable = false;
                _logger.LogInformation("Nothing for {Game} from {Place}: {Reason}", game.Name, name, ex.Message);
            }
        }

        if (reachable)
        {
            // Every place answered; what is still missing does not exist there, so it is not asked for at every start.
            await File.WriteAllTextAsync(asked, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }

        return media;
    }

    private async Task<GameMedia> FromEpicAsync(GameInfo game, GameMedia media, string cache)
    {
        var epic = EpicPictures(game);
        if (media.Cover is null && epic.Cover is { } tall)
        {
            media = media with { Cover = await SaveAsync(tall, Path.Combine(cache, "cover.jpg")) };
        }

        if (media.Hero is null && epic.Hero is { } wide)
        {
            media = media with { Hero = await SaveAsync(wide, Path.Combine(cache, "hero.jpg")) };
        }

        return media;
    }

    private async Task<GameMedia> FromSteamAsync(GameInfo game, GameMedia media, string cache, bool video)
    {
        if (await SteamIdAsync(game, cache) is not { } id)
        {
            return media;
        }

        using var page = JsonDocument.Parse(await TextAsync(new Uri($"https://store.steampowered.com/api/appdetails?appids={id}&filters=basic,screenshots,movies&l=english")));
        if (page.RootElement.ValueKind != JsonValueKind.Object || !page.RootElement.TryGetProperty(id, out var app) || !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return media;
        }

        if (media.Cover is null)
        {
            var cover = await SaveAsync(new Uri($"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/library_600x900.jpg"), Path.Combine(cache, "cover.jpg"))
                ?? (Text(data, "header_image") is { } header ? await SaveAsync(new Uri(header), Path.Combine(cache, "cover.jpg")) : null);
            media = media with { Cover = cover };
        }

        if (media.Logo is null)
        {
            media = media with { Logo = await SaveAsync(new Uri($"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/logo.png"), Path.Combine(cache, "logo.png")) };
        }

        if (Existing(cache, "hero.jpg") is null && data.TryGetProperty("screenshots", out var shots) && shots.ValueKind == JsonValueKind.Array && shots.GetArrayLength() > 0
            && Text(shots[0], "path_full") is { } shot)
        {
            media = media with { Hero = await SaveAsync(new Uri(shot), Path.Combine(cache, "hero.jpg")) ?? media.Hero };
        }

        if (video && data.TryGetProperty("movies", out var movies) && movies.ValueKind == JsonValueKind.Array)
        {
            var list = movies.EnumerateArray().Where(m => Text(m, "hls_h264") is not null).Select(m => (Text(m, "name") ?? string.Empty, Text(m, "hls_h264")!)).ToList();
            media = await WithTrailerAsync(media, list, cache, FootageSource.Steam);
        }

        return media;
    }

    private async Task<GameMedia> FromWebsiteAsync(GameInfo game, GameMedia media, string cache)
    {
        var site = Websites.FirstOrDefault(w => TrailerPicker.SameTitle(w.Key, game.Name)).Value;
        if (media.Video is not null || site.Page is null)
        {
            return media;
        }

        var page = new Uri(site.Page);
        if (WebClips.Pick(await TextAsync(page), page, site.Marker) is not { } clip)
        {
            _logger.LogInformation("No clip on {Page}", site.Page);
            return media;
        }

        using var response = await _http.GetAsync(Checked(clip), HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        using var whole = new MemoryStream();
        await using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            whole.Write(buffer, 0, read);
            if (whole.Length > LargestClip)
            {
                return media;
            }
        }

        return await KeepAsync(media, whole.ToArray(), cache, FootageSource.Website);
    }

    /// <summary>The Microsoft Store lists many games that Steam does not sell, such as Fortnite, VALORANT and Minecraft.</summary>
    private async Task<GameMedia> FromMicrosoftAsync(GameInfo game, GameMedia media, string cache, bool video)
    {
        const string Catalog = "https://displaycatalog.mp.microsoft.com/v7.0/";
        var ids = new List<string>();
        if (game.Launcher == GameLauncher.Xbox && game.StoreUri?.Split('/').Last() is { Length: 12 } own && own.All(char.IsAsciiLetterOrDigit))
        {
            ids.Add(own);
        }
        else
        {
            using var search = JsonDocument.Parse(await TextAsync(new Uri($"{Catalog}productFamilies/autosuggest?market=US&languages=en-US&productFamilyNames=Games&query={Uri.EscapeDataString(game.Name)}")));
            ids.AddRange(Items(search.RootElement, "Results").SelectMany(r => Items(r, "Products"))
                .Where(p => Text(p, "Title") is { } title && TrailerPicker.SameTitle(title, game.Name))
                .Select(p => Text(p, "ProductId")).OfType<string>().Where(i => i.All(char.IsAsciiLetterOrDigit)).Take(3));
        }

        if (ids.Count == 0)
        {
            return media;
        }

        using var details = JsonDocument.Parse(await TextAsync(new Uri($"{Catalog}products?bigIds={string.Join(',', ids)}&market=US&languages=en-US&MS-CV=DGU1mcuYo0WMMp.1")));
        var pages = Items(details.RootElement, "Products").SelectMany(p => Items(p, "LocalizedProperties").Take(1)).ToList();
        var pictures = pages.SelectMany(p => Items(p, "Images")).ToList();
        Uri? Picture(string size, params string[] purposes)
            => purposes.Select(purpose => pictures.Where(i => Text(i, "ImagePurpose") == purpose).Select(i => Text(i, "Uri")).FirstOrDefault(u => u is not null))
                .FirstOrDefault(u => u is not null) is { } address ? new Uri((address.StartsWith("//", StringComparison.Ordinal) ? "https:" : string.Empty) + address + size) : null;

        if (media.Cover is null && Picture("?w=600&h=900&q=90", "Poster", "BoxArt") is { } tall)
        {
            media = media with { Cover = await SaveAsync(tall, Path.Combine(cache, "cover.jpg")) };
        }

        if (media.Hero is null && Picture("?w=1920&h=1080&q=90", "Screenshot", "SuperHeroArt") is { } wide)
        {
            media = media with { Hero = await SaveAsync(wide, Path.Combine(cache, "hero.jpg")) };
        }

        if (video && media.Video is null)
        {
            var list = pages.SelectMany(p => Items(p, "CMSVideos")).Where(v => Text(v, "HLS") is { Length: > 0 }).Select(v => (Text(v, "Caption") ?? string.Empty, Text(v, "HLS")!)).ToList();
            media = await WithTrailerAsync(media, list, cache, FootageSource.MicrosoftStore);
        }

        return media;
    }

    /// <summary>Saves the most fitting trailer. A dead link leads to the next one.</summary>
    private async Task<GameMedia> WithTrailerAsync(GameMedia media, IReadOnlyList<(string Name, string Address)> trailers, string cache, FootageSource source)
    {
        foreach (var index in TrailerPicker.Ranked(trailers.Select(t => t.Name).ToList()).Take(4))
        {
            try
            {
                if (await LoopAsync(new Uri(trailers[index].Address)) is { } file)
                {
                    return await KeepAsync(media, file, cache, source);
                }
            }
            catch (Exception ex) when (IsExpected(ex) && ex is not IOException)
            {
                _logger.LogInformation("Trailer {Trailer} skipped: {Reason}", trailers[index].Name, ex.Message);
            }
        }

        return media;
    }

    private async Task<GameMedia> KeepAsync(GameMedia media, byte[] file, string cache, FootageSource source)
    {
        var path = Path.Combine(cache, "loop.mp4");
        if (_broken.ContainsKey(path))
        {
            return media;
        }

        await File.WriteAllTextAsync(Path.Combine(cache, "source.txt"), source.ToString());
        await WriteAsync(path, file);
        Prune();
        return media with { Video = path, Source = source };
    }

    private static FootageSource SourceOf(string cache)
        => Existing(cache, "source.txt") is { } note && Enum.TryParse<FootageSource>(File.ReadAllText(note), out var source) ? source : FootageSource.Steam;

    private static IEnumerable<JsonElement> Items(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : Enumerable.Empty<JsonElement>();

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
        if (File.Exists(note) && DateTime.UtcNow - File.GetLastWriteTimeUtc(note) < TimeSpan.FromDays(14))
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

    /// <summary>About twenty seconds from a trailer, put together as one file; null when the stream is not made of MP4 parts.</summary>
    private async Task<byte[]?> LoopAsync(Uri master)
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
        return file;
    }

    // ------------------------------------------------------------------ The user's own recordings

    /// <summary>A clip chosen by the user, or the newest recording that Game Bar, NVIDIA or AMD saved under the game's name.</summary>
    private string? OwnClip(GameInfo game)
    {
        if (_config.Current.Clips.TryGetValue(game.Id, out var chosen) && File.Exists(chosen) && !_broken.ContainsKey(chosen))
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
            var fromGameBar = Directory.Exists(captures) ? Directory.EnumerateFiles(captures, plain + " 20*") : [];
            return inFolder.Concat(fromGameBar)
                .Where(f => VideoTypes.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && !_broken.ContainsKey(f))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ Small helpers

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? Existing(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        return File.Exists(path) ? path : null;
    }

    private static string SafeName(string id) => string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_'))[..Math.Min(id.Length, 80)];

    private async Task<string> TextAsync(Uri uri) => await _http.GetStringAsync(Checked(uri));

    private async Task<byte[]> BytesAsync(Uri uri) => await _http.GetByteArrayAsync(Checked(uri));

    /// <summary>Store pages decide the addresses, so only the known hosts of the stores and publishers are contacted, always encrypted.</summary>
    private static Uri Checked(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && AllowedHosts.Any(h => h[0] == '.' ? uri.Host.EndsWith(h, StringComparison.OrdinalIgnoreCase) : uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase))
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

    /// <summary>Marks a loop as used, because Windows often does not keep track of when a file was last read.</summary>
    private static void Touch(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In use right now, so it is in no danger of being removed.
        }
    }

    /// <summary>Keeps the cache small: the loops that were not used for the longest time go first.</summary>
    private void Prune()
    {
        var loops = new DirectoryInfo(_folder).EnumerateFiles("loop.mp4", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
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
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use right now; it goes next time.
                }
            }
        }
    }
}
