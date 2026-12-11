using System.Reflection;
using System.Runtime.InteropServices;

namespace avgstef.App;

/// <summary>Product and build information shown in the UI and logs.</summary>
public static class AppInfo
{
    public const string ProductName = "avgstef";

    public static string Version { get; } = ReadVersion();

    public static string RuntimeDescription => RuntimeInformation.FrameworkDescription;

    private static string ReadVersion()
    {
        var informational = typeof(AppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
        {
            return typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }

        // The SDK appends "+<commit>" when building from a Git repository; keep the readable part.
        var plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus > 0 ? informational[..plus] : informational;
    }
}
