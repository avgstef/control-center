using avgstef.Core.Maintenance;

namespace avgstef.Modules.Maintenance;

/// <summary>Finds the biggest files in a folder. Read-only; it never deletes anything itself.</summary>
public static class LargeFileScanner
{
    public const long DefaultMinimumBytes = 100L * 1024 * 1024;

    public static Task<IReadOnlyList<LargeFile>> ScanAsync(
        string folder,
        long minimumBytes = DefaultMinimumBytes,
        int maxResults = 50,
        IProgress<int>? scanned = null,
        CancellationToken cancellationToken = default)
        => Task.Run<IReadOnlyList<LargeFile>>(() =>
        {
            var found = new PriorityQueue<LargeFile, long>();
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Offline,
            };

            var count = 0;
            foreach (var path in Directory.EnumerateFiles(folder, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++count % 2000 == 0)
                {
                    scanned?.Report(count);
                }

                try
                {
                    var info = new FileInfo(path);
                    if (info.Length < minimumBytes)
                    {
                        continue;
                    }

                    found.Enqueue(new LargeFile(info.FullName, info.Length, info.LastWriteTimeUtc), info.Length);
                    if (found.Count > maxResults)
                    {
                        found.Dequeue();
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip files that cannot be read.
                }
            }

            scanned?.Report(count);
            var list = new List<LargeFile>(found.Count);
            while (found.Count > 0)
            {
                list.Add(found.Dequeue());
            }

            list.Reverse();
            return list;
        }, cancellationToken);
}
