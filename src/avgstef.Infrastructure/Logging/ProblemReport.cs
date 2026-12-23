using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace avgstef.Infrastructure.Logging;

/// <summary>
/// A report the user can read and send to get help. It is built from the log, but only from what the program itself says:
/// the fixed text of each entry, plain numbers and the place in the code. Names, folders, games, addresses and every other
/// value stay on the PC.
/// </summary>
public static partial class ProblemReport
{
    public const int MostEntries = 300;

    /// <param name="facts">Lines such as "Windows: 11 24H2". The caller makes sure they hold nothing personal.</param>
    public static string Build(IEnumerable<string> facts, IEnumerable<string> logLines, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(logLines);
        var text = new StringBuilder();
        text.AppendLine("avgstef problem report");
        text.AppendLine(now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        text.AppendLine("Nothing was sent. Names, folders and games are left out. Read it before you share it.");
        text.AppendLine();
        foreach (var fact in facts)
        {
            text.AppendLine(fact);
        }

        text.AppendLine();
        text.AppendLine("What avgstef noted, newest last:");
        foreach (var entry in logLines.Select(Clean).OfType<string>().TakeLast(MostEntries))
        {
            text.AppendLine(entry);
        }

        return text.ToString();
    }

    /// <summary>One log line without personal values, or null when it is no log line.</summary>
    internal static string? Clean(string line)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "level") is not { } level)
            {
                return null;
            }

            var time = Text(root, "timestamp") is { } stamp && DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                ? at.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : "?";
            var category = Text(root, "category")?.Split('.').Last() ?? "?";
            var message = Fill(Text(root, "template") ?? "(text left out)", root);
            var entry = $"{time} {level} {category}: {message}";
            if (root.TryGetProperty("exception", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                entry += $"\n    {Text(error, "type")}";
                foreach (var step in (Text(error, "details") ?? string.Empty).Split('\n').Select(s => s.Trim()).Where(s => s.StartsWith("at ", StringComparison.Ordinal)).Take(12))
                {
                    // "at Method(arguments) in C:\folder\file.cs:line 5" keeps the method only.
                    var end = step.IndexOf(" in ", StringComparison.Ordinal);
                    entry += $"\n      {(end > 0 ? step[..end] : step)}";
                }
            }

            return entry;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Puts numbers and yes or no back into the fixed text. Everything else could be personal and becomes a dash.</summary>
    private static string Fill(string template, JsonElement root)
        => Placeholder().Replace(template, match =>
            root.TryGetProperty("properties", out var values) && values.ValueKind == JsonValueKind.Object
                && values.TryGetProperty(match.Groups[1].Value, out var value)
                && value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
                ? value.ToString()
                : "-");

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"\{@?([A-Za-z0-9_]+)[^}]*\}")]
    private static partial Regex Placeholder();
}
