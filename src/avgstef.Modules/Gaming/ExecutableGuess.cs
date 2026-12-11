namespace avgstef.Modules.Gaming;

/// <summary>
/// Picks a game's main program inside its install folder when the launcher does not say which one it is. Installers,
/// crash reporters, anti-cheat and redistributables are skipped; names that match the game and Unreal "Shipping"
/// builds score highest.
/// </summary>
public static class ExecutableGuess
{
    private const int MaxDepth = 4;
    private const int MaxFiles = 3000;
    private const int MaxFolders = 1500;

    private static readonly string[] SkippedNameParts =
    [
        "unins", "setup", "install", "redist", "vcredist", "vc_redist", "dxsetup", "dotnet", "crash", "report", "uploader",
        "updater", "easyanticheat", "eac_", "battleye", "beservice", "cefprocess", "webhelper", "prereq", "ue4prereq",
        "touchup", "cleanup", "dxwebsetup", "physx", "oalinst", "directx", "handler", "elevate", "notification",
    ];

    private static readonly string[] SkippedFolders =
    [
        "_commonredist", "redist", "redistributables", "directx", "support", "__installer", "installer", "easyanticheat",
        "battleye", "prerequisites", "_redist", "vcredist", "dotnetfx", "extras", "crashreportclient",
    ];

    public static string? Pick(string installFolder, string gameName)
    {
        if (string.IsNullOrWhiteSpace(installFolder) || !Directory.Exists(installFolder))
        {
            return null;
        }

        var candidates = new List<(string Path, int Depth, long Size)>();
        var folders = 0;
        Collect(installFolder, 0, candidates, ref folders);
        if (candidates.Count == 0)
        {
            return null;
        }

        var key = Normalize(gameName);
        var folderKey = Normalize(Path.GetFileName(installFolder.TrimEnd('\\', '/')));
        return candidates
            .Select(c => (c.Path, Score: Score(c.Path, c.Depth, c.Size, key, folderKey)))
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Path.Length)
            .First().Path;
    }

    public static bool IsSkippedName(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        return SkippedNameParts.Any(lower.Contains);
    }

    private static void Collect(string folder, int depth, List<(string, int, long)> into, ref int folders)
    {
        // Bounded so a game with a huge folder tree cannot slow the library scan down.
        if (depth > MaxDepth || into.Count >= MaxFiles || ++folders > MaxFolders)
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.exe"))
            {
                if (!IsSkippedName(Path.GetFileName(file)))
                {
                    long size;
                    try
                    {
                        size = new FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                        size = 0;
                    }

                    into.Add((file, depth, size));
                }
            }

            foreach (var sub in Directory.EnumerateDirectories(folder))
            {
                var name = Path.GetFileName(sub).ToLowerInvariant();
                if (!SkippedFolders.Contains(name) && (File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0)
                {
                    Collect(sub, depth + 1, into, ref folders);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Unreadable folders are skipped.
        }
    }

    private static double Score(string path, int depth, long size, string gameKey, string folderKey)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var key = Normalize(name);
        var score = Math.Log10(Math.Max(size, 1)) * 2; // bigger programs are more likely the game
        if (key.Length > 0 && (gameKey.Contains(key, StringComparison.Ordinal) || key.Contains(gameKey, StringComparison.Ordinal)))
        {
            score += 12;
        }

        if (key.Length > 0 && folderKey.Length > 0 && (folderKey.Contains(key, StringComparison.Ordinal) || key.Contains(folderKey, StringComparison.Ordinal)))
        {
            score += 8;
        }

        if (name.Contains("shipping", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\Binaries\Win64\", StringComparison.OrdinalIgnoreCase))
        {
            score += 10; // Unreal: the real game process
        }

        if (name.Contains("launcher", StringComparison.OrdinalIgnoreCase) || name.Contains("config", StringComparison.OrdinalIgnoreCase)
            || name.Contains("settings", StringComparison.OrdinalIgnoreCase) || name.Contains("editor", StringComparison.OrdinalIgnoreCase)
            || name.Contains("server", StringComparison.OrdinalIgnoreCase))
        {
            score -= 6;
        }

        if (name.Contains("x86", StringComparison.OrdinalIgnoreCase) || name.EndsWith("32", StringComparison.Ordinal))
        {
            score -= 2;
        }

        return score - depth;
    }

    /// <summary>Letters and digits only, lower case: "Counter-Strike 2" → "counterstrike2".</summary>
    internal static string Normalize(string? text)
        => new((text ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
