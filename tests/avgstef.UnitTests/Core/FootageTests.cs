using System.Buffers.Binary;
using avgstef.Core.Configuration;
using avgstef.Core.Gaming;

namespace avgstef.UnitTests.Core;

public class FootageTests
{
    private const string Master = """
        #EXTM3U
        #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",URI="audio.m3u8"
        #EXT-X-STREAM-INF:BANDWIDTH=5800000,CODECS="avc1.640029",RESOLUTION=1920x1080,FRAME-RATE=30
        v0.m3u8
        #EXT-X-STREAM-INF:BANDWIDTH=2600000,CODECS="avc1.640029",RESOLUTION=1280x720,FRAME-RATE=30
        v1.m3u8
        """;

    [Fact]
    public void The_sharpest_quality_that_fits_is_chosen()
    {
        var variants = HlsPlaylist.ParseMaster(Master);
        Assert.Equal(2, variants.Count);
        Assert.Equal("v0.m3u8", HlsPlaylist.Pick(variants, 1080)!.Uri);
        Assert.Equal("v1.m3u8", HlsPlaylist.Pick(variants, 900)!.Uri);
        Assert.Equal("v1.m3u8", HlsPlaylist.Pick(variants, 100)!.Uri);
        Assert.Null(HlsPlaylist.Pick([], 1080));
    }

    [Fact]
    public void The_loop_skips_the_opening_logos_and_has_the_wanted_length()
    {
        var text = "#EXTM3U\n#EXT-X-MAP:URI=\"init.m4s\"\n" + string.Concat(Enumerable.Range(1, 20).Select(i => $"#EXTINF:3,\nc{i}.m4s\n"));
        var media = HlsPlaylist.ParseMedia(text);
        Assert.Equal("init.m4s", media.InitUri);
        Assert.Equal(["c7.m4s", "c8.m4s", "c9.m4s", "c10.m4s", "c11.m4s", "c12.m4s"], HlsPlaylist.PickLoop(media, 18));
    }

    [Fact]
    public void A_short_trailer_is_used_completely()
        => Assert.Equal(["a", "b"], HlsPlaylist.PickLoop(new HlsMedia("i", [("a", 3), ("b", 3)]), 18));

    [Fact]
    public void Gameplay_wins_over_live_action()
    {
        Assert.Equal(2, TrailerPicker.BestIndex(["Cinematic Trailer", "Season 3", "F2P Launch_Gameplay Trailer", "Live Action Trailer"]));
        Assert.Equal(0, TrailerPicker.BestIndex(["DEMOLITION"]));
        Assert.Equal(-1, TrailerPicker.BestIndex([]));
    }

    [Fact]
    public void Names_match_only_when_it_is_the_same_game()
    {
        Assert.True(TrailerPicker.SameGame("Rocket League®", "ROCKET LEAGUE"));
        Assert.False(TrailerPicker.SameGame("Rocket League Sideswipe", "Rocket League"));
        Assert.False(TrailerPicker.SameGame("", ""));
    }

    [Fact]
    public void Parts_from_the_middle_start_at_zero()
    {
        var file = Box("ftyp", new byte[4]).Concat(Part(90_000)).Concat(Box("mdat", new byte[10])).Concat(Part(180_000)).ToArray();

        Mp4Fragments.StartAtZero(file);

        Assert.Equal([0UL, 90_000UL], Times(file));
    }

    [Fact]
    public void Damaged_files_are_left_alone()
    {
        byte[] file = [0, 0, 0, 200, (byte)'m', (byte)'o', (byte)'o', (byte)'f', 1, 2];
        var copy = file.ToArray();
        Mp4Fragments.StartAtZero(file);
        Assert.Equal(copy, file);
    }

    [Fact]
    public void Older_settings_move_to_the_calm_look_once_and_keep_the_accent()
    {
        var settings = new AppSettings { SchemaVersion = 3, Accent = AccentTheme.Violet, Surface = SurfaceStyle.Aurora, Glow = GlowLevel.Vivid, BackgroundPattern = BackgroundPattern.Grid };
        Assert.True(AppSettingsMigrator.Migrate(settings));
        Assert.Equal((AccentTheme.Violet, SurfaceStyle.Graphite, GlowLevel.Normal, BackgroundPattern.None), (settings.Accent, settings.Surface, settings.Glow, settings.BackgroundPattern));
    }

    private static byte[] Part(ulong time)
    {
        var tfdt = new byte[12];
        tfdt[0] = 1;
        BinaryPrimitives.WriteUInt64BigEndian(tfdt.AsSpan(4), time);
        return Box("moof", Box("traf", Box("tfdt", tfdt)));
    }

    private static byte[] Box(string type, byte[] content)
    {
        var box = new byte[content.Length + 8];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        content.CopyTo(box, 8);
        return box;
    }

    private static List<ulong> Times(byte[] file)
    {
        var found = new List<ulong>();
        for (var i = 0; i <= file.Length - 16; i++)
        {
            if (file.AsSpan(i, 4).SequenceEqual("tfdt"u8))
            {
                found.Add(BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(i + 8)));
            }
        }

        return found;
    }

    [Theory]
    [InlineData("VALORANT PC", "VALORANT", true)]
    [InlineData("Roblox - Windows", "Roblox", true)]
    [InlineData("Minecraft for Windows", "Minecraft", true)]
    [InlineData("Call of Duty®: Warzone™", "Call of Duty: Warzone", true)]
    [InlineData("Fortnite - 800 V-Bucks", "Fortnite", false)]
    [InlineData("Minecraft Legends", "Minecraft", false)]
    public void Store_titles_match_without_the_platform(string title, string name, bool expected)
        => Assert.Equal(expected, TrailerPicker.SameTitle(title, name));

    [Fact]
    public void Trailers_are_ranked_so_a_dead_link_has_a_successor()
        => Assert.Equal([1, 2, 0], TrailerPicker.Ranked(["Official Music Video", "Gameplay Trailer", "Hush"]));

    [Fact]
    public void Website_clips_are_found_in_escaped_pages()
    {
        const string page = """<script>{"a":"https:\/\/cdn.example.com\/art.mp4","b":"https://cdn.example.com/play.mp4?tag=1"}</script><img src="https://cdn.example.com/x.jpg">""";
        var site = new Uri("https://www.example.com/en/");
        Assert.Equal("https://cdn.example.com/play.mp4", WebClips.Pick(page, site, null)?.ToString());
        Assert.Equal("https://cdn.example.com/art.mp4", WebClips.Pick(page, site, "ART")?.ToString());
        Assert.Equal("https://www.example.com/dam/loop.mp4", WebClips.Pick("{&#34;src&#34;:&#34;/dam/loop.mp4&#34;}", site, null)?.ToString());
        Assert.Null(WebClips.Pick("<p>nothing</p>", site, null));
    }

    [Fact]
    public void Short_trailers_start_at_the_beginning_and_leave_out_the_end()
    {
        var segments = Enumerable.Range(1, 6).Select(i => ($"s{i}", 7.0)).Append(("s7", 2.75)).ToList();
        Assert.Equal(["s1", "s2"], HlsPlaylist.PickLoop(new HlsMedia("init", segments), 18));
    }
}
