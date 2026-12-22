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
    Trailer,
}

/// <param name="Cover">Portrait cover, or null.</param>
/// <param name="Hero">Wide picture, shown until the video plays and when motion is off.</param>
/// <param name="Video">A short clip without sound that can be looped.</param>
public sealed record GameMedia(string? Cover, string? Hero, string? Video, FootageSource Source)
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

    /// <summary>
    /// Chooses the parts of a loop: about <paramref name="wanted"/> seconds from the first half of the trailer, after the
    /// logos and age ratings that open most of them.
    /// </summary>
    public static IReadOnlyList<string> PickLoop(HlsMedia media, double wanted)
    {
        ArgumentNullException.ThrowIfNull(media);
        var total = media.Segments.Sum(s => s.Seconds);
        var from = Math.Clamp(total * 0.3, 0, Math.Max(0, total - wanted));
        var chosen = new List<string>();
        double at = 0, taken = 0;
        foreach (var (uri, seconds) in media.Segments)
        {
            if (at >= from - 0.01 && taken < wanted)
            {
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
    private static readonly string[] Bad = ["live action", "teaser", "cinematic", "accolade", "cgi", "animation", "story", "soundtrack", "developer", "interview"];

    public static int BestIndex(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var best = -1;
        var bestScore = int.MinValue;
        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i] ?? string.Empty;
            var score = -i;
            score += name.Contains("gameplay", StringComparison.OrdinalIgnoreCase) ? 100 : 0;
            score += Good.Any(g => name.Contains(g, StringComparison.OrdinalIgnoreCase)) ? 10 : 0;
            score -= Bad.Any(b => name.Contains(b, StringComparison.OrdinalIgnoreCase)) ? 60 : 0;
            if (score > bestScore)
            {
                (best, bestScore) = (i, score);
            }
        }

        return best;
    }

    /// <summary>"Rocket League®" and "ROCKET LEAGUE" are the same game; "Rocket League Sideswipe" is not.</summary>
    public static bool SameGame(string a, string b) => Plain(a).Length > 0 && Plain(a) == Plain(b);

    private static string Plain(string name)
        => string.Concat((name ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();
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
