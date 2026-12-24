using System.Globalization;
using System.Text.RegularExpressions;

namespace avgstef.Resources.Controls;

/// <summary>
/// A text with one number in it, such as "12.4 GB" or "1,917 MHz", that can be written with any other number in the same
/// style. A text without a number, or with more than one ("1 h 42 min"), is not one of them.
/// </summary>
public sealed partial record RunningNumber(string Before, double Value, string After, int Decimals, string Point, string Group)
{
    public static RunningNumber? Read(string? text)
    {
        if (string.IsNullOrEmpty(text) || Shape().Match(text) is not { Success: true } match)
        {
            return null;
        }

        var (whole, part) = (match.Groups["whole"].Value, match.Groups["part"].Value);
        var group = match.Groups["group"].Value;
        var digits = group.Length > 0 ? whole.Replace(group, string.Empty, StringComparison.Ordinal) : whole;
        if (digits.Length > 12 || !double.TryParse($"{digits}.{(part.Length > 0 ? part : "0")}", NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return new RunningNumber(match.Groups["before"].Value, value, match.Groups["after"].Value, part.Length, match.Groups["point"].Value, group);
    }

    /// <summary>True when both say the same thing with another number, so one can run into the other.</summary>
    public bool IsLike(RunningNumber? other) => other is not null && Before == other.Before && After == other.After;

    public string At(double value)
    {
        var plain = Math.Max(0, value).ToString("F" + Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        var (whole, part) = Decimals > 0 ? (plain[..^(Decimals + 1)], plain[^Decimals..]) : (plain, string.Empty);
        for (var i = whole.Length - 3; Group.Length > 0 && i > 0; i -= 3)
        {
            whole = whole.Insert(i, Group);
        }

        return Before + whole + (Decimals > 0 ? Point + part : string.Empty) + After;
    }

    // Three digits after a separator are thousands ("1,917"), one or two are decimals ("12.4").
    [GeneratedRegex(@"^(?<before>\D*?)(?<whole>[1-9]\d{0,2}(?:(?<group>[., '’\u00A0\u202F])\d{3})(?:\k<group>\d{3})*|\d+)(?:(?<point>[.,])(?<part>\d{1,2}))?(?<after>(?!\d)\D*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
