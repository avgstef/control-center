using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using avgstef.Core.Gaming;

namespace avgstef.App.Hud;

/// <summary>The colours and the drawn scene of a game. The room light of the whole window follows them.</summary>
public sealed record GameLook(int Scene, Color Sky, Color Back, Color Front, Color Edge, Color Second)
{
    public static GameLook Default { get; } = Make(0, 0x2A1524, 0x7A2C2A, 0xFFB067, 0xFF7A1A, 0x8A2F5C);

    private static readonly GameLook[] Looks =
    [
        Default,
        Make(1, 0x10243A, 0x2F6E8F, 0xBFE6EE, 0x4CC3F0, 0x2A4FA8),
        Make(2, 0x16301F, 0x3F7A45, 0xF0C35A, 0x8EDB5A, 0xC79A2A),
        Make(3, 0x251A3D, 0x6C4BC4, 0xD9CBFF, 0xA078FF, 0xD0409A),
        Make(4, 0x1C2126, 0x4B565F, 0xFF5A48, 0xFF5A48, 0x4A6272),
        Make(5, 0x3A2B14, 0x8C6A32, 0xF3E2BC, 0xF2C063, 0x8C4A22),
        Make(6, 0x0E2F33, 0x1C6A70, 0x8FF0E4, 0x3FE6D2, 0x1F6FB0),
    ];

    /// <summary>Always the same look for the same name.</summary>
    public static GameLook For(string name)
    {
        var index = Array.IndexOf(Demo.DemoGames.Names, name);
        if (index >= 0)
        {
            return Looks[index % Looks.Length];
        }

        uint hash = 2166136261;
        foreach (var c in name.ToUpperInvariant())
        {
            hash = (hash ^ c) * 16777619;
        }

        return Looks[hash % (uint)Looks.Length];
    }

    /// <summary>The strongest colour in a cover picture, bright enough to act as a light. Null when the picture cannot be read.</summary>
    public static Color? LightOf(string picturePath)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = 32;
            image.UriSource = new Uri(picturePath);
            image.EndInit();
            var source = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[source.PixelWidth * source.PixelHeight * 4];
            source.CopyPixels(pixels, source.PixelWidth * 4, 0);

            // Vote per hue, weighted by how colourful and bright each pixel is.
            var votes = new double[24];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var (hue, saturation, value) = ToHsv(pixels[i + 2], pixels[i + 1], pixels[i]);
                votes[(int)(hue / 15) % 24] += saturation * saturation * value;
            }

            var best = Array.IndexOf(votes, votes.Max());
            return votes[best] < 1.5 ? null : FromHsv((best * 15) + 7.5, 0.74, 1);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>The same scene lit in another colour.</summary>
    public GameLook LitBy(Color light)
    {
        var (hue, _, _) = ToHsv(light.R, light.G, light.B);
        return this with { Edge = light, Second = FromHsv((hue + 320) % 360, 0.7, 0.6) };
    }

    internal static (double Hue, double Saturation, double Value) ToHsv(byte red, byte green, byte blue)
    {
        double r = red / 255.0, g = green / 255.0, b = blue / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var delta = max - Math.Min(r, Math.Min(g, b));
        if (delta <= 0)
        {
            return (0, 0, max);
        }

        var hue = max == r ? (g - b) / delta % 6 : max == g ? ((b - r) / delta) + 2 : ((r - g) / delta) + 4;
        return (((hue * 60) + 360) % 360, delta / max, max);
    }

    internal static Color FromHsv(double hue, double saturation, double value)
    {
        double Channel(double n)
        {
            var k = (n + (hue / 60)) % 6;
            return value - (value * saturation * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1))));
        }

        return Color.FromRgb((byte)Math.Round(Channel(5) * 255), (byte)Math.Round(Channel(3) * 255), (byte)Math.Round(Channel(1) * 255));
    }

    private static GameLook Make(int scene, uint sky, uint back, uint front, uint edge, uint second)
        => new(scene, Rgb(sky), Rgb(back), Rgb(front), Rgb(edge), Rgb(second));

    private static Color Rgb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
}

/// <summary>Short sentences about sessions.</summary>
public static class PlayText
{
    public static string LastPlayed(GameSessionReport report, DateTimeOffset now)
    {
        var days = (now.LocalDateTime.Date - report.Started.LocalDateTime.Date).Days;
        var when = days switch
        {
            <= 0 => "today",
            1 => "yesterday",
            < 7 => "on " + report.Started.LocalDateTime.ToString("dddd", CultureInfo.InvariantCulture),
            _ => "on " + report.Started.LocalDateTime.ToString("d MMMM", CultureInfo.InvariantCulture),
        };
        return $"Last played {when}, {Services.GameBoostService.FormatDuration(report.Ended - report.Started)}";
    }
}
