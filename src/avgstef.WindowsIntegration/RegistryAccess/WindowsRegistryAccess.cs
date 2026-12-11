using avgstef.Core.Optimization;
using Microsoft.Win32;
using CoreHive = avgstef.Core.Optimization.RegistryHive;
using CoreValueType = avgstef.Core.Optimization.RegistryValueType;

namespace avgstef.WindowsIntegration.RegistryAccess;

/// <summary>Registry access for tweaks, always using the 64-bit registry view.</summary>
public sealed class WindowsRegistryAccess : IRegistryAccess
{
    public RegistryReadResult Read(CoreHive hive, string keyPath, string valueName)
    {
        using var root = OpenRoot(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        if (key is null)
        {
            return new RegistryReadResult(false, false, null, null);
        }

        var value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null)
        {
            return new RegistryReadResult(true, false, null, null);
        }

        var kind = key.GetValueKind(valueName);
        CoreValueType? type = kind switch
        {
            RegistryValueKind.DWord => CoreValueType.DWord,
            RegistryValueKind.String or RegistryValueKind.ExpandString => CoreValueType.String,
            _ => null,
        };
        return new RegistryReadResult(true, true, type, value);
    }

    public string? FindTopmostMissingKey(CoreHive hive, string keyPath)
    {
        using var root = OpenRoot(hive);
        var parts = keyPath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var depth = 1; depth <= parts.Length; depth++)
        {
            var path = string.Join('\\', parts.Take(depth));
            using var key = root.OpenSubKey(path, writable: false);
            if (key is null)
            {
                return path;
            }
        }

        return null;
    }

    public void Write(CoreHive hive, string keyPath, string valueName, CoreValueType type, object value)
    {
        using var root = OpenRoot(hive);
        using var key = root.CreateSubKey(keyPath, writable: true)
                        ?? throw new IOException($"Could not open or create {keyPath}.");
        key.SetValue(valueName, value, type == CoreValueType.DWord ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    public void DeleteValue(CoreHive hive, string keyPath, string valueName)
    {
        using var root = OpenRoot(hive);
        using var key = root.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void DeleteKeyTree(CoreHive hive, string keyPath)
    {
        using var root = OpenRoot(hive);
        root.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
    }

    public IReadOnlyList<string> GetSubKeyNames(CoreHive hive, string keyPath)
    {
        using var root = OpenRoot(hive);
        using var key = keyPath.Length == 0 ? null : root.OpenSubKey(keyPath, writable: false);
        return (keyPath.Length == 0 ? root : key)?.GetSubKeyNames() ?? [];
    }

    private static RegistryKey OpenRoot(CoreHive hive)
        => RegistryKey.OpenBaseKey(hive == CoreHive.CurrentUser ? Microsoft.Win32.RegistryHive.CurrentUser : Microsoft.Win32.RegistryHive.LocalMachine, RegistryView.Registry64);
}
