using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace avgstef.Core.Gaming;

/// <summary>Where the pictures and the short video of a game come from.</summary>
public enum FootageSource
{
    None,

    /// <summary>A recording the user made or chose.</summary>
    OwnClip,

    /// <summary>The publisher's trailer from the game's Steam page.</summary>
    Steam,

    /// <summary>The publisher's trailer from the game's Microsoft Store page.</summary>
    MicrosoftStore,

    /// <summary>A clip from the game's own website.</summary>
    Website,
}

/// <param name="Cover">Portrait cover, or null.</param>
/// <param name="Hero">Wide picture, shown until the video plays and when motion is off.</param>
/// <param name="Video">A short clip without sound that can be looped.</param>
/// <param name="Logo">The game's title as a transparent picture, or null.</param>
public sealed record GameMedia(string? Cover, string? Hero, string? Video, FootageSource Source, string? Logo = null)
{
    public static GameMedia Empty { get; } = new(null, null, null, FootageSource.None);
}

/// <summary>One video quality in a stream.</summary>
public sealed record HlsVariant(string Uri, int Width, int Height, int Bandwidth);

/// <summary>The part files of one quality.</summary>
public sealed record HlsMedia(string? InitUri, IReadOnlyList<(string Uri, double Seconds)> Segments);

/// <summary>Reads the small text files that describe a trailer (HTTP Live Streaming).</summary>
public static partial class HlsPlaylist
{
    public static IReadOnlyList<HlsVariant> ParseMaster(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var variants = new List<HlsVariant>();
        string? info = null;
        foreach (var line in Lines(text))
        {
            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
            {
                info = line;
            }
            else if (info is not null && !line.StartsWith('#'))
            {
                var size = Resolution().Match(info);
                var rate = Bandwidth().Match(info);
                variants.Add(new HlsVariant(line, Number(size.Groups[1].Value), Number(size.Groups[2].Value), Number(rate.Groups[1].Value)));
                info = null;
            }
        }

        return variants;
    }

    /// <summary>The sharpest quality that is not taller than <paramref name="maxHeight"/>; the smallest one when all are.</summary>
    public static HlsVariant? Pick(IReadOnlyList<HlsVariant> variants, int maxHeight)
    {
        ArgumentNullException.ThrowIfNull(variants);
        return variants.Where(v => v.Height <= maxHeight).OrderByDescending(v => v.Height).ThenByDescending(v => v.Bandwidth).FirstOrDefault()
            ?? variants.OrderBy(v => v.Height).FirstOrDefault();
    }

    public static HlsMedia ParseMedia(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string? init = null;
        double seconds = 0;
        var segments = new List<(string, double)>();
        foreach (var line in Lines(text))
        {
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                init = MapUri().Match(line) is { Success: true } map ? map.Groups[1].Value : null;
            }
            else if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                var value = line["#EXTINF:".Length..].Split(',')[0];
                seconds = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            }
            else if (!line.StartsWith('#'))
            {
                segments.Add((line, seconds));
            }
        }

        return new HlsMedia(init, segments);
    }

    private const double ShortTrailer = 50;

    /// <summary>
    /// Chooses the parts of a loop: up to about <paramref name="wanted"/> seconds. Long trailers open with logos and age
    /// ratings, so their loop starts later; short ones show the game at once and end with logos.
    /// </summary>
    public static IReadOnlyList<string> PickLoop(HlsMedia media, double wanted)
    {
        ArgumentNullException.ThrowIfNull(media);
        var total = media.Segments.Sum(s => s.Seconds);
        var from = total < ShortTrailer ? 0 : Math.Clamp(total * 0.3, 0, Math.Max(0, total - wanted));
        var chosen = new List<string>();
        double at = 0, taken = 0;
        foreach (var (uri, seconds) in media.Segments)
        {
            if (at >= from - 0.01)
            {
                if (chosen.Count > 0 && taken + seconds > wanted + 1)
                {
                    break;
                }

                chosen.Add(uri);
                taken += seconds;
            }

            at += seconds;
        }

        return chosen;
    }

    private static IEnumerable<string> Lines(string text)
        => text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    private static int Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    [GeneratedRegex(@"RESOLUTION=(\d+)x(\d+)")]
    private static partial Regex Resolution();

    [GeneratedRegex(@"[:,]BANDWIDTH=(\d+)")]
    private static partial Regex Bandwidth();

    [GeneratedRegex("URI=\"([^\"]+)\"")]
    private static partial Regex MapUri();
}

/// <summary>Chooses the trailer that shows the game being played.</summary>
public static class TrailerPicker
{
    private static readonly string[] Good = ["gameplay", "overview", "features", "season", "launch"];
    private static readonly string[] Bad = ["music", "anthem", "live action", "teaser", "cinematic", "accolade", "cgi", "animation", "story", "soundtrack", "developer", "interview"];

    public static int BestIndex(IReadOnlyList<string> names) => Ranked(names) is { Count: > 0 } ranked ? ranked[0] : -1;

    /// <summary>All trailers, the most fitting first, so the next one can be used when a link is dead.</summary>
    public static IReadOnlyList<int> Ranked(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return Enumerable.Range(0, names.Count).OrderByDescending(i => Score(names[i] ?? string.Empty, i)).ToList();
    }

    private static int Score(string name, int position)
        => (name.Contains("gameplay", StringComparison.OrdinalIgnoreCase) ? 100 : 0)
           + (Good.Any(g => name.Contains(g, StringComparison.OrdinalIgnoreCase)) ? 10 : 0)
           - (Bad.Any(b => name.Contains(b, StringComparison.OrdinalIgnoreCase)) ? 60 : 0)
           - position;

    /// <summary>"Rocket League®" and "ROCKET LEAGUE" are the same game; "Rocket League Sideswipe" is not.</summary>
    public static bool SameGame(string a, string b) => Plain(a).Length > 0 && Plain(a) == Plain(b);

    /// <summary>Like <see cref="SameGame"/>, but "VALORANT PC" and "Roblox - Windows" also match the plain name.</summary>
    public static bool SameTitle(string storeTitle, string name) => SameGame(WithoutPlatform(storeTitle), WithoutPlatform(name));

    private static string WithoutPlatform(string title)
    {
        var text = (title ?? string.Empty).Trim();
        for (var cut = true; cut;)
        {
            cut = false;
            foreach (var ending in Platforms)
            {
                if (text.Length > ending.Length && text.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                {
                    text = text[..^ending.Length].TrimEnd(' ', '-', '–', ':');
                    cut = true;
                }
            }
        }

        return text;
    }

    private static readonly string[] Platforms = [" for Windows", " - Windows", " - Xbox", " for PC", " PC", " Standard Edition", " (Game Preview)", " (PC)"];

    private static string Plain(string name)
        => string.Concat((name ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();
}

/// <summary>Finds the clips on a game's own website.</summary>
public static partial class WebClips
{
    /// <summary>The full address of the clip whose address contains <paramref name="marker"/>, else the last MP4 on the page (a WebM only when there is no MP4): sites open with artwork and show the game further down.</summary>
    public static Uri? Pick(string html, Uri page, string? marker)
    {
        ArgumentNullException.ThrowIfNull(html);
        var text = html.Replace("\\u002F", "/", StringComparison.OrdinalIgnoreCase).Replace("\\/", "/", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal).Replace("&#34;", "\"", StringComparison.Ordinal).Replace("&quot;", "\"", StringComparison.Ordinal);
        var all = Address().Matches(text).Select(m => m.Value).Distinct(StringComparer.Ordinal).ToList();
        var clip = (marker is null ? null : all.FirstOrDefault(u => u.Contains(marker, StringComparison.OrdinalIgnoreCase))) ?? all.LastOrDefault(u => u.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) ?? all.LastOrDefault();
        return clip is not null && Uri.TryCreate(page, clip, out var address) ? address : null;
    }

    [GeneratedRegex("(?:https:/)?/[^\"'\\\\\\s)<>]+?\\.(?:mp4|webm)", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}

/// <summary>
/// Parts cut from the middle of a trailer still carry their original times, so a player would wait before showing them.
/// This moves the first part to zero and keeps the distance between the parts.
/// </summary>
public static class Mp4Fragments
{
    public static void StartAtZero(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        ulong? first = null;
        foreach (var (offset, wide) in Times(file, 0, file.Length))
        {
            var span = file.AsSpan(offset);
            var time = wide ? BinaryPrimitives.ReadUInt64BigEndian(span) : BinaryPrimitives.ReadUInt32BigEndian(span);
            first ??= time;
            var moved = time >= first.Value ? time - first.Value : 0;
            if (wide)
            {
                BinaryPrimitives.WriteUInt64BigEndian(span, moved);
            }
            else
            {
                BinaryPrimitives.WriteUInt32BigEndian(span, (uint)moved);
            }
        }
    }

    /// <summary>Finds every "tfdt" box, which holds the start time of a part, inside moof and traf boxes.</summary>
    private static IEnumerable<(int Offset, bool Wide)> Times(byte[] file, int start, int end)
    {
        var at = start;
        while (at + 8 <= end)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
            var type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
            var header = 8;
            if (size == 1 && at + 16 <= end)
            {
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(at + 8));
                header = 16;
            }

            if (size < header || at + size > end)
            {
                yield break;
            }

            if (type is "moof" or "traf")
            {
                foreach (var found in Times(file, at + header, (int)(at + size)))
                {
                    yield return found;
                }
            }
            else if (type == "tfdt" && size >= header + 8)
            {
                var wide = file[at + header] == 1;
                if (!wide || size >= header + 12)
                {
                    yield return (at + header + 4, wide);
                }
            }

            at += (int)size;
        }
    }
}
