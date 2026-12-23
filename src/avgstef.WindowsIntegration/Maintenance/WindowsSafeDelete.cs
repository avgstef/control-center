using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using avgstef.Core.Maintenance;
using Microsoft.Win32.SafeHandles;

namespace avgstef.WindowsIntegration.Maintenance;

/// <summary>
/// Deletes through an open handle: Windows says where the opened file really is, and exactly that file is deleted.
/// Swapping a folder for a link between the check and the deletion therefore changes nothing.
/// </summary>
public sealed class WindowsSafeDelete : ISafeDelete
{
    private const uint Delete = 0x00010000;
    private const uint ReadAttributes = 0x80;
    private const uint ShareAll = 0x1 | 0x2 | 0x4;
    private const uint OpenExisting = 3;
    private const uint OpenLinkItself = 0x00200000;
    private const uint OpenFolders = 0x02000000;
    private const int AttributeTagInfo = 9;
    private const int DispositionInfo = 4;
    private const int DispositionInfoEx = 21;
    private const uint DeleteEvenReadOnly = 0x1 | 0x10;

    public string? ResolveFolder(string path)
    {
        using var handle = CreateFile(path, ReadAttributes, ShareAll, 0, OpenExisting, OpenFolders, 0);
        return handle.IsInvalid ? null : FinalPath(handle);
    }

    public bool TryDelete(string path, string realRoot, bool isFolder)
    {
        using var handle = CreateFile(path, Delete | ReadAttributes, ShareAll, 0, OpenExisting, OpenLinkItself | OpenFolders, 0);
        if (handle.IsInvalid)
        {
            throw Error(path);
        }

        if (!GetFileInformationByHandleEx(handle, AttributeTagInfo, out var info, Marshal.SizeOf<AttributeTag>()))
        {
            throw Error(path);
        }

        var attributes = (FileAttributes)info.Attributes;
        if ((attributes & FileAttributes.ReparsePoint) != 0
            || (attributes & FileAttributes.Directory) != 0 != isFolder
            || FinalPath(handle) is not { } real
            || !real.StartsWith(Path.TrimEndingDirectorySeparator(realRoot) + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var flags = DeleteEvenReadOnly;
        if (SetFileInformationByHandle(handle, DispositionInfoEx, ref flags, sizeof(uint)))
        {
            return true;
        }

        // Drives without NTFS only know the older way.
        var delete = (byte)1;
        return SetFileInformationByHandle(handle, DispositionInfo, ref delete, sizeof(byte)) ? true : throw Error(path);
    }

    private static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandle(handle, buffer, buffer.Capacity, 0);
        if (length > buffer.Capacity)
        {
            buffer.Capacity = length + 1;
            length = GetFinalPathNameByHandle(handle, buffer, buffer.Capacity, 0);
        }

        if (length == 0)
        {
            return null;
        }

        var path = buffer.ToString();
        return path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
            : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
            : path;
    }

    private static IOException Error(string path)
    {
        var error = Marshal.GetLastPInvokeError();
        return new IOException($"{path}: {new Win32Exception(error).Message}", unchecked((int)0x80070000) | error);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag
    {
        public uint Attributes;
        public uint Tag;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, int length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out AttributeTag info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref uint info, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, ref byte info, int size);
}
