namespace avgstef.Core.SystemInfo;

public enum CompatibilityLevel
{
    Supported,
    Limited,
    Unsupported,
}

public sealed record CompatibilityAssessment(CompatibilityLevel Level, string Summary);

/// <summary>Decides how well the detected Windows build is supported. Windows 11 is the primary target.</summary>
public static class WindowsCompatibility
{
    public const int Windows11FirstBuild = 22000;

    /// <summary>Windows 10 version 2004 (20H1).</summary>
    public const int Windows10MinimumBuild = 19041;

    public static CompatibilityAssessment Assess(OperatingSystemInfo os)
    {
        ArgumentNullException.ThrowIfNull(os);

        if (os.BuildNumber >= Windows11FirstBuild)
        {
            return new(CompatibilityLevel.Supported, "Windows 11 is avgstef's primary supported platform.");
        }

        if (os.BuildNumber >= Windows10MinimumBuild)
        {
            return new(CompatibilityLevel.Limited,
                "Windows 10 detected. avgstef targets Windows 11 first, so some upcoming modules may be unavailable on this system.");
        }

        return new(CompatibilityLevel.Unsupported,
            $"Windows build {os.BuildNumber} is older than avgstef supports (build {Windows10MinimumBuild} or newer). Features that change the system will stay disabled.");
    }
}

public static class WindowsProductNameNormalizer
{
    /// <summary>
    /// Windows 11 still reports "Windows 10 ..." in the registry ProductName value.
    /// The build number is authoritative, so the name is corrected here.
    /// </summary>
    public static string Normalize(string productName, int buildNumber)
    {
        if (string.IsNullOrWhiteSpace(productName))
        {
            return buildNumber >= WindowsCompatibility.Windows11FirstBuild ? "Windows 11" : "Windows";
        }

        const string Windows10 = "Windows 10";
        if (buildNumber >= WindowsCompatibility.Windows11FirstBuild
            && productName.StartsWith(Windows10, StringComparison.OrdinalIgnoreCase))
        {
            return "Windows 11" + productName[Windows10.Length..];
        }

        return productName.Trim();
    }
}
