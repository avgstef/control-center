using avgstef.App.Services;
using avgstef.Core.Configuration;

namespace avgstef.UnitTests.App;

/// <summary>Text must be readable on every surface of every look. 4.5 is what the web guidelines ask for normal text.</summary>
public class ContrastTests
{
    /// <summary>The text colours of the design system, from the brightest to the quietest.</summary>
    private static readonly (string Name, string Key)[] Texts = [("text", "Color.TextPrimary"), ("quiet text", "Color.TextSecondary"), ("muted text", "Color.TextMuted")];

    [Fact]
    public void Text_is_readable_on_every_surface_of_every_look()
    {
        var colours = Colours();
        var bad = new List<string>();
        foreach (var (look, p) in ThemeService.Palettes)
        {
            foreach (var (place, colour) in new[] { ("page", p.Page), ("panel", p.Panel), ("raised", p.Raised), ("rail", p.Rail) })
            {
                foreach (var (name, key) in Texts)
                {
                    var contrast = Contrast(colours[key], colour);
                    if (contrast < 4.5)
                    {
                        bad.Add($"{look}, {name} on {place}: {contrast:0.0}");
                    }
                }
            }
        }

        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Every_look_has_surfaces()
        => Assert.All(Enum.GetValues<SurfaceStyle>(), s => Assert.True(ThemeService.Palettes.ContainsKey(s)));

    private static Dictionary<string, uint> Colours()
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "src", "avgstef.Resources", "Themes", "Colors.xaml")))
        {
            folder = Path.GetDirectoryName(folder);
        }

        Assert.NotNull(folder);
        var xaml = System.Xml.Linq.XDocument.Load(Path.Combine(folder, "src", "avgstef.Resources", "Themes", "Colors.xaml"));
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return xaml.Root!.Elements().Where(e => e.Name.LocalName == "Color" && e.Value.Trim().Length is 7 or 9)
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => Convert.ToUInt32(e.Value.Trim()[1..], 16));
    }

    private static double Contrast(uint a, uint b)
    {
        var (light, dark) = (Luminance(a), Luminance(b));
        return (Math.Max(light, dark) + 0.05) / (Math.Min(light, dark) + 0.05);
    }

    private static double Luminance(uint colour)
    {
        static double Part(uint value)
        {
            var c = (value & 0xFF) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Part(colour >> 16)) + (0.7152 * Part(colour >> 8)) + (0.0722 * Part(colour));
    }
}
