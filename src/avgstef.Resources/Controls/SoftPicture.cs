namespace avgstef.Resources.Controls;

/// <summary>Blurs and colours small pictures in memory (four bytes per pixel: blue, green, red, unused).</summary>
public static class SoftPicture
{
    /// <summary>Three box blurs, which together look like a Gaussian blur.</summary>
    public static void Blur(byte[] pixels, int width, int height, int radius)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var other = new byte[pixels.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            Lines(pixels, other, width, height, 4, width * 4, radius);
            Lines(other, pixels, height, width, width * 4, 4, radius);
        }
    }

    public static void Saturate(byte[] pixels, double amount)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var grey = (0.0722 * pixels[i]) + (0.7152 * pixels[i + 1]) + (0.2126 * pixels[i + 2]);
            for (var c = 0; c < 3; c++)
            {
                pixels[i + c] = (byte)Math.Clamp(grey + ((pixels[i + c] - grey) * amount), 0, 255);
            }
        }
    }

    /// <summary>Darkens only what is brighter than <paramref name="most"/> (0–255) and keeps its colour.</summary>
    public static void Limit(byte[] pixels, double most)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        for (var i = 0; i + 3 < pixels.Length; i += 4)
        {
            var light = (0.0722 * pixels[i]) + (0.7152 * pixels[i + 1]) + (0.2126 * pixels[i + 2]);
            if (light > most)
            {
                var scale = most / light;
                for (var c = 0; c < 3; c++)
                {
                    pixels[i + c] = (byte)(pixels[i + c] * scale);
                }
            }
        }
    }

    private static void Lines(byte[] from, byte[] to, int length, int count, int step, int next, int radius)
    {
        var window = (radius * 2) + 1;
        for (var line = 0; line < count; line++)
        {
            for (var c = 0; c < 4; c++)
            {
                var start = (line * next) + c;
                int At(int i) => from[start + (Math.Clamp(i, 0, length - 1) * step)];
                var sum = 0;
                for (var i = -radius; i <= radius; i++)
                {
                    sum += At(i);
                }

                for (var i = 0; i < length; i++)
                {
                    to[start + (i * step)] = (byte)(sum / window);
                    sum += At(i + radius + 1) - At(i - radius);
                }
            }
        }
    }
}
