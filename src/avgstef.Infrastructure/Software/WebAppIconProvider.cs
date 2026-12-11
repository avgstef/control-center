using System.Text.RegularExpressions;
using avgstef.Core.Configuration;
using avgstef.Core.Software;
using Microsoft.Extensions.Logging;

namespace avgstef.Infrastructure.Software;

public interface IAppIconProvider
{
    /// <summary>Path of a cached icon file for the app, or null when none is available.</summary>
    Task<string?> GetIconPathAsync(CatalogApp app, CancellationToken cancellationToken = default);
}

/// <summary>
/// Fetches an app's icon from its publisher's own website (the icon declared in the homepage, or the standard
/// apple-touch-icon / favicon locations) and caches it in <c>%LOCALAPPDATA%\avgstef\cache\icons</c>.
/// HTTPS only, small files only, PNG/ICO/JPEG/GIF only; nothing but the page request is sent. Can be turned off in Settings.
/// </summary>
public sealed partial class WebAppIconProvider : IAppIconProvider
{
    public const int MaxIconBytes = 512 * 1024;
    private const int MaxPageBytes = 1024 * 1024;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(30);

    private readonly HttpClient _http;
    private readonly ISettingsService _settings;
    private readonly ILogger<WebAppIconProvider> _logger;
    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _parallel = new(4, 4);

    public WebAppIconProvider(HttpClient http, IAppPaths paths, ISettingsService settings, ILogger<WebAppIconProvider> logger)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentNullException.ThrowIfNull(paths);
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _cacheDirectory = Path.Combine(paths.CacheDirectory, "icons");
    }

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"\b(rel|href|sizes|type)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();

    public async Task<string?> GetIconPathAsync(CatalogApp app, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        var cached = FindCached(app.Id);
        if (cached is not null && (DateTime.UtcNow - File.GetLastWriteTimeUtc(cached)) < CacheLifetime)
        {
            return cached;
        }

        if (!_settings.Current.DownloadAppIcons
            || !Uri.TryCreate(app.Homepage, UriKind.Absolute, out var homepage)
            || homepage.Scheme != Uri.UriSchemeHttps)
        {
            return cached;
        }

        await _parallel.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var candidate in await GetCandidatesAsync(homepage, cancellationToken).ConfigureAwait(false))
            {
                var bytes = await TryDownloadAsync(candidate, MaxIconBytes, cancellationToken).ConfigureAwait(false);
                if (bytes is not null && DetectImageExtension(bytes) is { } extension)
                {
                    return Save(app.Id, bytes, extension);
                }
            }

            _logger.LogDebug("No usable icon found for {AppId}", app.Id);
            return cached;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Icon download failed for {AppId}", app.Id);
            return cached;
        }
        finally
        {
            _parallel.Release();
        }
    }

    /// <summary>Icon URLs declared in the page (largest first), then the conventional locations.</summary>
    public static IReadOnlyList<Uri> ParseIconLinks(string html, Uri baseUri)
    {
        var found = new List<(Uri Uri, int Score)>();
        foreach (Match tag in LinkTag().Matches(html))
        {
            string? rel = null, href = null, sizes = null, type = null;
            foreach (Match attribute in Attribute().Matches(tag.Value))
            {
                var value = attribute.Groups[2].Success ? attribute.Groups[2].Value
                    : attribute.Groups[3].Success ? attribute.Groups[3].Value
                    : attribute.Groups[4].Value;
                switch (attribute.Groups[1].Value.ToLowerInvariant())
                {
                    case "rel": rel = value.ToLowerInvariant(); break;
                    case "href": href = System.Net.WebUtility.HtmlDecode(value); break;
                    case "sizes": sizes = value; break;
                    case "type": type = value; break;
                }
            }

            if (rel is null || href is null || !(rel.Contains("icon", StringComparison.Ordinal)))
            {
                continue;
            }

            // WPF cannot draw SVG; skip vector-only and mask icons.
            if (rel.Contains("mask", StringComparison.Ordinal)
                || (type?.Contains("svg", StringComparison.OrdinalIgnoreCase) ?? false)
                || href.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                || href.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!Uri.TryCreate(baseUri, href, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                continue;
            }

            var score = rel.Contains("apple-touch", StringComparison.Ordinal) ? 180 : 32;
            if (sizes is not null && int.TryParse(sizes.Split('x', 'X')[0], out var size))
            {
                score = size;
            }

            found.Add((uri, score));
        }

        var origin = new Uri(baseUri.GetLeftPart(UriPartial.Authority));
        return found
            .OrderByDescending(f => Math.Min(f.Score, 256))
            .Select(f => f.Uri)
            .Append(new Uri(origin, "/apple-touch-icon.png"))
            .Append(new Uri(origin, "/favicon.ico"))
            .Distinct()
            .ToList();
    }

    /// <summary>Returns the file extension for supported raster images, by their signature bytes.</summary>
    public static string? DetectImageExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 8)
        {
            return null;
        }

        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        if (bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0x01 && bytes[3] == 0x00)
        {
            return ".ico";
        }

        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ".jpg";
        }

        return bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 ? ".gif" : null;
    }

    private async Task<IReadOnlyList<Uri>> GetCandidatesAsync(Uri homepage, CancellationToken cancellationToken)
    {
        var page = await TryDownloadAsync(homepage, MaxPageBytes, cancellationToken).ConfigureAwait(false);
        var html = page is null ? string.Empty : System.Text.Encoding.UTF8.GetString(page);
        return ParseIconLinks(html, homepage);
    }

    private async Task<byte[]?> TryDownloadAsync(Uri uri, int maxBytes, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode
            || response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps
            || response.Content.Headers.ContentLength > maxBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes)
            {
                return null;
            }
        }

        return buffer.ToArray();
    }

    private string? FindCached(string appId)
    {
        if (!Directory.Exists(_cacheDirectory))
        {
            return null;
        }

        var stem = SafeName(appId);
        return Directory.EnumerateFiles(_cacheDirectory, stem + ".*").FirstOrDefault();
    }

    private string Save(string appId, byte[] bytes, string extension)
    {
        Directory.CreateDirectory(_cacheDirectory);
        var stem = SafeName(appId);
        foreach (var old in Directory.EnumerateFiles(_cacheDirectory, stem + ".*"))
        {
            File.Delete(old);
        }

        var path = Path.Combine(_cacheDirectory, stem + extension);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static string SafeName(string appId)
        => string.Concat(appId.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_'));
}
