using System.Text.Json;
using System.Text.RegularExpressions;

namespace avgstef.Core.Updates;

/// <summary>A published version of avgstef itself.</summary>
public sealed partial record AppRelease(Version Version, Uri Page)
{
    public const string Repository = "https://github.com/avgstef/control-center";

    public string Name => $"avgstef {Version}";

    public bool IsNewerThan(string current) => ParseVersion(current) is { } now && Version > now;

    /// <summary>Reads GitHub's answer about the newest release; null when it is anything else.</summary>
    public static AppRelease? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && !IsTrue(root, "draft") && !IsTrue(root, "prerelease")
                && Text(root, "tag_name") is { } tag && ParseVersion(tag) is { } version
                && Uri.TryCreate(Text(root, "html_url"), UriKind.Absolute, out var page)
                && page.AbsoluteUri.StartsWith(Repository + "/releases/", StringComparison.OrdinalIgnoreCase)
                ? new AppRelease(version, page)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"v2.2.0", "Release1.0" and "2.2.0-beta" all carry a version with three numbers.</summary>
    public static Version? ParseVersion(string? text)
    {
        var match = Numbers().Match(text ?? string.Empty);
        return match.Success && int.TryParse(match.Groups[1].Value, out var major) && int.TryParse(match.Groups[2].Value, out var minor)
            ? new Version(major, minor, int.TryParse(match.Groups[3].Value, out var patch) ? patch : 0)
            : null;
    }

    private static bool IsTrue(JsonElement element, string name) => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?")]
    private static partial Regex Numbers();
}
