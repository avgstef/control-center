using System.Globalization;

namespace avgstef.Core.Formatting;

public static class ByteFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    /// <summary>Formats a byte count using binary (1024) multiples, e.g. "15.8 GB".</summary>
    public static string Format(double bytes, int decimals = 1, IFormatProvider? provider = null)
    {
        if (double.IsNaN(bytes) || double.IsInfinity(bytes))
        {
            return "—";
        }

        provider ??= CultureInfo.CurrentCulture;
        var negative = bytes < 0;
        var value = Math.Abs(bytes);
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var number = unit == 0
            ? value.ToString("0", provider)
            : value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), provider);
        return (negative ? "-" : string.Empty) + number + " " + Units[unit];
    }

    public static string FormatRate(double bytesPerSecond, IFormatProvider? provider = null)
        => Format(bytesPerSecond, 1, provider) + "/s";
}

public static class DurationFormatter
{
    /// <summary>Formats an uptime compactly, e.g. "3d 4h 12m", "4h 12m" or "12m 5s".</summary>
    public static string FormatUptime(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        var ci = CultureInfo.InvariantCulture;
        if (duration.TotalDays >= 1)
        {
            return string.Create(ci, $"{(int)duration.TotalDays}d {duration.Hours}h {duration.Minutes}m");
        }

        if (duration.TotalHours >= 1)
        {
            return string.Create(ci, $"{duration.Hours}h {duration.Minutes}m");
        }

        return string.Create(ci, $"{duration.Minutes}m {duration.Seconds}s");
    }
}
