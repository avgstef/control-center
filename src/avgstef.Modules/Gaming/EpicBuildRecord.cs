using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace avgstef.Modules.Gaming;

/// <summary>
/// The first fields of the build record that the Epic Games Launcher keeps in every game's ".egstore" folder. It names
/// the build and its start program, which is enough to recognise the game without the launcher's own files.
/// </summary>
public sealed record EpicBuildRecord(string AppName, string BuildVersion, string LaunchExe)
{
    private const uint Magic = 0x44BEC00C;
    private const int LongestText = 4096;

    /// <summary>Reads a record; null when the file is something else. Only the beginning is unpacked.</summary>
    public static EpicBuildRecord? Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var file = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        try
        {
            if (file.ReadUInt32() != Magic)
            {
                return null;
            }

            var header = file.ReadInt32();
            file.ReadBytes(8 + 20); // sizes and checksum
            var packed = (file.ReadByte() & 1) != 0;
            if (header is < 37 or > 1024)
            {
                return null;
            }

            stream.Seek(header, SeekOrigin.Begin);
            using var body = packed ? new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true) : stream;
            using var data = new BinaryReader(body, Encoding.UTF8, leaveOpen: true);
            data.ReadBytes(4 + 1 + 4 + 1 + 4); // size, version, feature level, file data flag, app number
            return new EpicBuildRecord(Text(data), Text(data), Text(data));
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>The name the launcher starts the game with, and a readable title. No app name for engines and tools.</summary>
    public static (string? App, string Name) Describe(EpicBuildRecord record, string folder)
    {
        ArgumentNullException.ThrowIfNull(record);
        var folderName = Path.GetFileName(folder.TrimEnd('\\', '/'));
        if (string.IsNullOrWhiteSpace(record.AppName) || record.AppName.StartsWith("UE_", StringComparison.OrdinalIgnoreCase))
        {
            return (null, folderName);
        }

        if (record.AppName.StartsWith("Fortnite", StringComparison.OrdinalIgnoreCase))
        {
            return ("Fortnite", "Fortnite");
        }

        if (record.AppName.StartsWith("Sugar", StringComparison.OrdinalIgnoreCase))
        {
            return ("Sugar", "Rocket League");
        }

        return (record.AppName, record.LaunchExe.StartsWith("TslGame", StringComparison.OrdinalIgnoreCase) ? "PUBG: BATTLEGROUNDS" : Title(record, folder, folderName));
    }

    private static string Title(EpicBuildRecord record, string folder, string folderName)
    {
        try
        {
            var program = Path.Combine(folder, record.LaunchExe.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(program) && FileVersionInfo.GetVersionInfo(program).ProductName?.Trim() is { Length: > 2 and <= 60 } product
                && !product.Contains("Unreal", StringComparison.OrdinalIgnoreCase) && !product.Contains("Bootstrap", StringComparison.OrdinalIgnoreCase))
            {
                return product;
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The folder name is used instead.
        }

        // "RedDeadRedemption2" reads better as "Red Dead Redemption 2".
        var title = new StringBuilder();
        for (var i = 0; i < folderName.Length; i++)
        {
            var c = folderName[i];
            var starts = i > 0 && ((char.IsUpper(c) && char.IsLower(folderName[i - 1])) || (char.IsDigit(c) && char.IsLetter(folderName[i - 1])));
            title.Append(starts ? " " : string.Empty).Append(c is '_' ? ' ' : c);
        }

        return title.ToString();
    }

    /// <summary>Epic stores a length first: positive for one byte per letter, negative for two.</summary>
    private static string Text(BinaryReader data)
    {
        var length = data.ReadInt32();
        if (length == 0)
        {
            return string.Empty;
        }

        if (Math.Abs((long)length) > LongestText)
        {
            throw new InvalidDataException("Not an Epic build record.");
        }

        var bytes = data.ReadBytes(length > 0 ? length : -length * 2);
        return (length > 0 ? Encoding.Latin1 : Encoding.Unicode).GetString(bytes).TrimEnd('\0');
    }
}
