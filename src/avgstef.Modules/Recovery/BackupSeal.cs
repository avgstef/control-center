using System.Security;
using System.Security.Cryptography;
using System.Text;
using avgstef.Core.Optimization;

namespace avgstef.Modules.Recovery;

/// <summary>
/// Proves that a backup is still the one avgstef wrote. The files lie in a folder that every program can change, but they
/// are restored with administrator rights. Their fingerprint is kept where only administrators can write.
/// </summary>
public sealed class BackupSeal(IRegistryAccess registry)
{
    internal const string Key = @"SOFTWARE\avgstef\Backups";

    private readonly IRegistryAccess _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    /// <summary>Remembers the fingerprint of a finished backup. Needs administrator rights.</summary>
    public void Set(string folder)
    {
        using var files = Open(folder);
        _registry.Write(RegistryHive.LocalMachine, Key, NameOf(folder), RegistryValueType.String, files.Fingerprint);
    }

    public void Forget(string folder)
    {
        try
        {
            if (_registry.Read(RegistryHive.LocalMachine, Key, NameOf(folder)).ValueExists)
            {
                _registry.DeleteValue(RegistryHive.LocalMachine, Key, NameOf(folder));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            // Without administrator rights the entry stays. It says nothing about a folder that is gone.
        }
    }

    /// <summary>
    /// Null when the backup is unchanged; then <paramref name="files"/> keeps its files from being changed until it is
    /// disposed. Otherwise the reason not to use it.
    /// </summary>
    public string? Check(string folder, out IDisposable? files)
    {
        files = null;
        if (_registry.Read(RegistryHive.LocalMachine, Key, NameOf(folder)).Value is not string expected)
        {
            return "This backup is from an older avgstef, or was made without administrator rights, so nothing proves that other programs left it alone. "
                + $"Nothing was changed. If you trust it, open it yourself: {folder}";
        }

        var open = Open(folder);
        if (!string.Equals(open.Fingerprint, expected, StringComparison.OrdinalIgnoreCase))
        {
            open.Dispose();
            return $"The backup was changed after avgstef wrote it, so it was not used: {folder}";
        }

        files = open;
        return null;
    }

    private static string NameOf(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));

    private static OpenFiles Open(string folder)
    {
        var streams = new List<FileStream>();
        try
        {
            var text = new StringBuilder();
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                         .Select(f => (Full: f, Name: Path.GetRelativePath(folder, f).Replace('\\', '/').ToUpperInvariant())).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                var stream = new FileStream(path.Full, FileMode.Open, FileAccess.Read, FileShare.Read);
                streams.Add(stream);
                text.Append(path.Name).Append('|').Append(Convert.ToHexString(SHA256.HashData(stream))).Append('\n');
            }

            return new OpenFiles(streams, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))));
        }
        catch
        {
            streams.ForEach(s => s.Dispose());
            throw;
        }
    }

    private sealed class OpenFiles(List<FileStream> streams, string fingerprint) : IDisposable
    {
        public string Fingerprint { get; } = fingerprint;

        public void Dispose() => streams.ForEach(s => s.Dispose());
    }
}
