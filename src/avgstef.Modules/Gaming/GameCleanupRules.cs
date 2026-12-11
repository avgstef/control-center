using avgstef.Core.Maintenance;
using avgstef.Modules.Maintenance;

namespace avgstef.Modules.Gaming;

/// <summary>
/// Cleanup for gamers: graphics driver shader caches and launcher web caches. Everything here is rebuilt
/// automatically; caches are skipped while their launcher runs, and recent files are left alone.
/// </summary>
public static class GameCleanupRules
{
    /// <summary>Launchers whose start-up entry the Gaming page can turn off.</summary>
    public static IReadOnlyList<string> LauncherKeywords { get; } =
    [
        "steam", "epicgameslauncher", "epic games", "battle.net", "eadesktop", "ea desktop", "origin", "ubisoft", "upc.exe", "uplay",
        "galaxyclient", "gog galaxy", "riotclient", "riot client", "xboxpcapp", "playnite", "rockstar", "launcher.exe", "bethesda",
    ];

    public static bool IsLauncher(StartupItem item)
        => LauncherKeywords.Any(k => item.Name.Contains(k, StringComparison.OrdinalIgnoreCase) || item.Command.Contains(k, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<CleanupRule> ForWindows(IEnumerable<string> steamLibraries)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var localLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var oneHour = TimeSpan.FromHours(1);
        string[] steamProcesses = ["steam", "steamwebhelper"];

        return
        [
            new("game-dx-shaders", "DirectX shader cache", "Shaders Windows compiled for games. Rebuilt automatically; the first launch of a game afterwards may stutter briefly.",
                "Icon.Gpu", [Path.Combine(local, "D3DSCache")], ["*"], oneHour),
            new("game-nvidia-shaders", "NVIDIA shader cache", "DirectX, OpenGL and Vulkan shaders built by the NVIDIA driver. Clearing it helps after a driver update.",
                "Icon.Gpu",
                [
                    Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache"),
                    Path.Combine(localLow, "NVIDIA", "PerDriverVersion", "DXCache"), Path.Combine(localLow, "NVIDIA", "PerDriverVersion", "GLCache"),
                    Path.Combine(programData, "NVIDIA Corporation", "NV_Cache"),
                ],
                ["*"], oneHour),
            new("game-amd-shaders", "AMD shader cache", "DirectX, OpenGL and Vulkan shaders built by the AMD driver. Clearing it helps after a driver update.",
                "Icon.Gpu",
                [
                    Path.Combine(local, "AMD", "DxCache"), Path.Combine(local, "AMD", "DxcCache"), Path.Combine(local, "AMD", "GLCache"),
                    Path.Combine(local, "AMD", "VkCache"), Path.Combine(local, "AMD", "OglCache"),
                ],
                ["*"], oneHour),
            new("game-intel-shaders", "Intel shader cache", "Shaders built by the Intel graphics driver.",
                "Icon.Gpu", [Path.Combine(localLow, "Intel", "ShaderCache")], ["*"], oneHour),
            new("game-steam-shaders", "Steam shader pre-caches", "Shaders Steam downloaded for your games. Steam downloads or rebuilds them; games may stutter at first. Skipped while Steam runs.",
                "Icon.Gamepad", steamLibraries.Select(l => Path.Combine(l, "steamapps", "shadercache")).ToList(), ["*"], oneHour,
                BlockingProcesses: steamProcesses, SelectedByDefault: false),
            new("game-steam-web", "Steam web cache", "Store and community pages Steam cached. Skipped while Steam runs.",
                "Icon.Network", [Path.Combine(local, "Steam", "htmlcache")], ["*"], TimeSpan.Zero,
                BlockingProcesses: steamProcesses),
            new("game-epic-web", "Epic Games Launcher web cache", "Store pages the Epic launcher cached. Skipped while the launcher runs.",
                "Icon.Network", CleanupRules.SubFolders(Path.Combine(local, "EpicGamesLauncher", "Saved"), string.Empty)
                    .Where(p => Path.GetFileName(p.TrimEnd('\\')).StartsWith("webcache", StringComparison.OrdinalIgnoreCase)).ToList(),
                ["*"], TimeSpan.Zero, BlockingProcesses: ["EpicGamesLauncher", "EpicWebHelper"]),
            new("game-battlenet-cache", "Battle.net cache", "Cached launcher data. Skipped while Battle.net runs.",
                "Icon.Network", [Path.Combine(programData, "Battle.net", "Agent", "data", "cache"), Path.Combine(local, "Battle.net", "Cache")], ["*"], TimeSpan.Zero,
                BlockingProcesses: ["Battle.net", "Agent"]),
        ];
    }
}
