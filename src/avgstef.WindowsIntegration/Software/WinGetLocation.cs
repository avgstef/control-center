using System.Runtime.InteropServices;

namespace avgstef.WindowsIntegration.Software;

/// <summary>
/// Where WinGet really is. Windows only offers it through a shortcut in a folder that every program of the user can write
/// to. That is fine with normal rights, but as administrator avgstef starts the protected program itself.
/// </summary>
public static class WinGetLocation
{
    private const string Family = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
    private const string Program = "winget.exe";
    private const int MoreData = 122;

    public static string? Find() => Find(Environment.IsPrivilegedProcess);

    internal static string? Find(bool asAdministrator)
    {
        var shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", Program);
        return !asAdministrator && Path.Exists(shortcut) ? shortcut : FindProtected();
    }

    private static string? FindProtected()
    {
        var store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps") + "\\";
        return Packages()
            .Select(PackageFolder)
            .OfType<string>()
            .Select(f => Path.GetFullPath(Path.Combine(f, Program)))
            .FirstOrDefault(p => p.StartsWith(store, StringComparison.OrdinalIgnoreCase) && File.Exists(p));
    }

    private static List<string> Packages()
    {
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(Family, ref count, null, ref length, null) != MoreData || count == 0)
        {
            return [];
        }

        var names = new nint[count];
        var buffer = new char[length];
        var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            return GetPackagesByPackageFamily(Family, ref count, names, ref length, buffer) == 0
                ? names.Take((int)count).Select(n => Marshal.PtrToStringUni(n)).OfType<string>().ToList()
                : [];
        }
        finally
        {
            pin.Free();
        }
    }

    private static string? PackageFolder(string fullName)
    {
        uint length = 0;
        if (GetPackagePathByFullName(fullName, ref length, null) != MoreData)
        {
            return null;
        }

        var path = new char[length];
        return GetPackagePathByFullName(fullName, ref length, path) == 0 ? new string(path).TrimEnd('\0') : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, [In, Out] nint[]? names, ref uint length, [In, Out] char[]? buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagePathByFullName(string fullName, ref uint length, [In, Out] char[]? path);
}
