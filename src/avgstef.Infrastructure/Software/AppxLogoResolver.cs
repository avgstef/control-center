using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace avgstef.Infrastructure.Software;

/// <summary>What a Store app looks like: its logo file and the name from its manifest, when readable.</summary>
public sealed record AppxAppearance(string? LogoPath, string? DisplayName);

/// <summary>
/// Finds a Store app's logo inside its own install folder by reading AppxManifest.xml. Apps ship logos in several
/// sizes (".targetsize-48", ".scale-200", ...); the best small, unplated variant is picked. Only files inside the
/// app's folder are ever returned, and nothing is downloaded.
/// </summary>
public static class AppxLogoResolver
{
    private const long MaxLogoBytes = 512 * 1024;

    private static readonly string[] Preferred =
    [
        ".targetsize-48_altform-unplated", ".targetsize-48_altform-lightunplated", ".targetsize-64_altform-unplated",
        ".targetsize-48", ".targetsize-64", ".targetsize-32_altform-unplated", ".targetsize-32",
        ".scale-200", ".scale-150", ".scale-125", ".scale-100", ".scale-400",
    ];

    public static AppxAppearance Resolve(string? installLocation)
    {
        if (string.IsNullOrWhiteSpace(installLocation) || !Directory.Exists(installLocation))
        {
            return new AppxAppearance(null, null);
        }

        var manifest = Path.Combine(installLocation, "AppxManifest.xml");
        if (!File.Exists(manifest))
        {
            return new AppxAppearance(null, null);
        }

        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4_000_000 };
            using var reader = XmlReader.Create(manifest, settings);
            var document = XDocument.Load(reader);

            var visual = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
            var candidates = new[]
            {
                visual?.Attribute("Square44x44Logo")?.Value,
                visual?.Attribute("Square150x150Logo")?.Value,
                document.Descendants().FirstOrDefault(e => e.Name.LocalName == "Logo" && e.Parent?.Name.LocalName == "Properties")?.Value,
            };

            string? logo = null;
            foreach (var relative in candidates.Where(c => !string.IsNullOrWhiteSpace(c)))
            {
                logo = FindVariant(installLocation, relative!);
                if (logo is not null)
                {
                    break;
                }
            }

            var name = visual?.Attribute("DisplayName")?.Value
                       ?? document.Descendants().FirstOrDefault(e => e.Name.LocalName == "DisplayName" && e.Parent?.Name.LocalName == "Properties")?.Value;
            if (name is not null && (name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) || name.Length > 80))
            {
                name = null;
            }

            return new AppxAppearance(logo, name?.Trim());
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new AppxAppearance(null, null);
        }
    }

    /// <summary>"Assets\Square44x44Logo.png" may exist as-is or only as qualified variants next to it.</summary>
    internal static string? FindVariant(string root, string relative)
    {
        var clean = relative.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var exact = Path.GetFullPath(Path.Combine(root, clean));
        if (!IsInside(exact, root))
        {
            return null;
        }

        var folder = Path.GetDirectoryName(exact);
        if (folder is null || !Directory.Exists(folder))
        {
            return null;
        }

        var stem = Path.GetFileNameWithoutExtension(exact);
        var extension = Path.GetExtension(exact);
        var variants = Directory.EnumerateFiles(folder, stem + "*" + extension)
            .Where(f => !Path.GetFileName(f).Contains("contrast-", StringComparison.OrdinalIgnoreCase))
            .Where(f => new FileInfo(f).Length is > 0 and <= MaxLogoBytes)
            .ToList();

        foreach (var qualifier in Preferred)
        {
            var match = variants.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(stem + qualifier, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        if (File.Exists(exact) && new FileInfo(exact).Length is > 0 and <= MaxLogoBytes)
        {
            return exact;
        }

        return variants.OrderBy(f => f.Length).FirstOrDefault();
    }

    /// <summary>"Microsoft.WindowsCalculator" → "Windows Calculator"; used when the manifest has no plain name.</summary>
    public static string FriendlyName(string packageName)
    {
        var name = packageName;
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0 && dot < name.Length - 1)
        {
            name = name[(dot + 1)..];
        }

        name = name.Replace('.', ' ').Replace('_', ' ');
        name = CamelBoundary().Replace(name, " ");
        return string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsInside(string path, string root)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        return path.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly Regex CamelBoundaryRegex = new("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static Regex CamelBoundary() => CamelBoundaryRegex;
}
