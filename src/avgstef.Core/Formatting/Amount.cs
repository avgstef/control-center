using System.Globalization;

namespace avgstef.Core.Formatting;

/// <summary>Writes a number with its noun, so that no text has to say "file(s)".</summary>
public static class Amount
{
    /// <param name="one">The noun for one, for example "app update". An s is added for every other number.</param>
    public static string Of(long number, string one, string? many = null)
        => $"{number.ToString("N0", CultureInfo.CurrentCulture)} {(number == 1 ? one : many ?? one + "s")}";

    /// <summary>The verb or word that goes with the number, for example Is(n) or Is(n, "was", "were").</summary>
    public static string Is(long number, string one = "is", string many = "are") => number == 1 ? one : many;
}
