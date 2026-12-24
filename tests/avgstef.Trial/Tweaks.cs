using avgstef.Core.Optimization;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Persistence;
using avgstef.Modules.Optimization;
using avgstef.WindowsIntegration.Optimization;
using avgstef.WindowsIntegration.RegistryAccess;
using avgstef.WindowsIntegration.Software;
using avgstef.WindowsIntegration.SystemInfo;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace avgstef.Trial;

/// <summary>Applies the real tweaks to the real Windows and looks with its own eyes whether undo brings everything back.</summary>
internal static class Tweaks
{
    private static readonly WindowsSystemActionRunner Actions = new(new ProcessRunner(), NullLogger<WindowsSystemActionRunner>.Instance);

    private static IEnumerable<TweakDefinition> Offered
#if OLD
        => TweakCatalog.All;
#else
        => TweakCatalog.All.Where(t => !t.IsRetired);
#endif

    private static (TweakEngine Engine, SqliteChangeJournal Journal) Open()
    {
        var paths = new AppPaths();
        paths.EnsureDirectoriesExist();
        var journal = new SqliteChangeJournal(paths, NullLogger<SqliteChangeJournal>.Instance);
        var engine = new TweakEngine(new WindowsRegistryAccess(), journal, new WindowsSystemInfoProvider(NullLogger<WindowsSystemInfoProvider>.Instance),
            NullLogger<TweakEngine>.Instance, TimeProvider.System, Actions);
        return (engine, journal);
    }

    /// <summary>Every place in the registry that this version of avgstef can change.</summary>
    public static int WritePlaces(string file)
    {
        var lines = TweakCatalog.All.SelectMany(t => t.Changes).Select(Place).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        File.WriteAllLines(file, lines);
        Console.WriteLine($"{TweakCatalog.All.Count()} tweaks, {lines.Count} places");
        return 0;
    }

    private static string Place(RegistryChange c) => $"{c.Hive}\t{c.KeyPath}\t{c.ValueName}";

    public static async Task<int> SnapshotAsync(string file, string[] otherPlaces)
    {
        var places = TweakCatalog.All.SelectMany(t => t.Changes).Select(Place).Concat(otherPlaces.SelectMany(File.ReadAllLines));
        var lines = Read(places);
        lines.AddRange(await ReadActionsAsync(TweakCatalog.All.SelectMany(t => t.SystemActions)));
        File.WriteAllLines(file, lines);
        Console.WriteLine($"{Path.GetFileName(file)}: {lines.Count} lines");
        return 0;
    }

    /// <summary>Reads the registry directly, without any of avgstef's own code.</summary>
    private static List<string> Read(IEnumerable<string> places)
    {
        var lines = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in places.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var parts = place.Split('\t');
            using var hive = RegistryKey.OpenBaseKey(parts[0] == nameof(avgstef.Core.Optimization.RegistryHive.CurrentUser) ? Microsoft.Win32.RegistryHive.CurrentUser : Microsoft.Win32.RegistryHive.LocalMachine, RegistryView.Registry64);
            foreach (var path in Expand(hive, parts[1]))
            {
                RegistryKey? key = null;
                try
                {
                    key = hive.OpenSubKey(path);
                }
                catch (System.Security.SecurityException)
                {
                    lines.Add($"{parts[0]}\\{path} is locked");
                    continue;
                }

                using (key)
                {
                    lines.Add($"{parts[0]}\\{path} [{parts[2]}] = {Show(key, parts[2])}");
                }

                // Keys that a tweak has to create must be gone again after undo, all the way up.
                for (var up = path; up.Contains('\\', StringComparison.Ordinal); up = up[..up.LastIndexOf('\\')])
                {
                    try
                    {
                        using var there = hive.OpenSubKey(up);
                        lines.Add($"{parts[0]}\\{up} : {(there is null ? "no key" : "key")}");
                    }
                    catch (System.Security.SecurityException)
                    {
                    }
                }
            }
        }

        return [.. lines];
    }

    private static string Show(RegistryKey? key, string name)
    {
        var value = key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value is null ? "nothing" : $"{key!.GetValueKind(name)} " + value switch
        {
            byte[] bytes => Convert.ToHexString(bytes),
            string[] texts => string.Join('|', texts),
            _ => value.ToString(),
        };
    }

    private static List<string> Expand(RegistryKey hive, string path)
    {
        var found = new List<string> { string.Empty };
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var last = Array.LastIndexOf(parts, "*");
        for (var i = 0; i < parts.Length; i++)
        {
            found = parts[i] != "*"
                ? found.Select(f => f.Length == 0 ? parts[i] : $"{f}\\{parts[i]}").ToList()
                : found.SelectMany(f => Names(hive, f).Select(n => $"{f}\\{n}")).ToList();
        }

        return last < 0 ? found : found.Take(5000).ToList();
    }

    private static string[] Names(RegistryKey hive, string path)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            return key?.GetSubKeyNames() ?? [];
        }
        catch (System.Security.SecurityException)
        {
            return [];
        }
    }

    private static async Task<List<string>> ReadActionsAsync(IEnumerable<SystemAction> actions)
    {
        var lines = new List<string>();
        foreach (var action in actions.DistinctBy(a => a.BackupKey))
        {
            var state = await Actions.ReadAsync(action);
            lines.Add($"{action.BackupKey} = {(state.Available ? state.Error is null ? state.Current ?? "nothing" : "unreadable" : "not here")}");
        }

        return lines;
    }

    public static int Compare(string before, string after)
    {
        var differences = Differences(File.ReadAllLines(before), File.ReadAllLines(after));
        differences.ForEach(d => Console.WriteLine("DIFFERENT " + d));
        Console.WriteLine($"{differences.Count} differences between {Path.GetFileName(before)} and {Path.GetFileName(after)}");
        return Math.Min(differences.Count, 90);
    }

    private static List<string> Differences(IEnumerable<string> before, IEnumerable<string> after)
    {
        var a = before.ToHashSet(StringComparer.Ordinal);
        var b = after.ToHashSet(StringComparer.Ordinal);
        return [.. a.Except(b).Select(l => "was: " + l), .. b.Except(a).Select(l => "is:  " + l)];
    }

    /// <summary>One tweak after the other: apply, apply again, undo. Afterwards everything must be as before.</summary>
    public static async Task<int> EachAsync()
    {
        var (engine, journal) = Open();
        using var _ = journal;
        int good = 0, notHere = 0, refused = 0, bad = 0;
        foreach (var tweak in Offered)
        {
            var places = tweak.Changes.Select(Place).ToList();
            async Task<List<string>> Look() => [.. Read(places), .. await ReadActionsAsync(tweak.SystemActions)];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var before = await Look();
            var status = (await engine.GetStatusAsync([tweak]))[0].State;
            if (status == TweakState.Unsupported)
            {
                notHere++;
                Console.WriteLine($"not here   {tweak.Id}");
                continue;
            }

            var problems = new List<string>();
            var applied = await engine.ApplyAsync(tweak);
            if (applied.Succeeded)
            {
                var now = (await engine.GetStatusAsync([tweak]))[0].State;
                if (now != TweakState.Applied)
                {
                    problems.Add($"reads {now} after it was applied");
                }

                if (status != TweakState.Applied && Differences(before, await Look()).Count == 0)
                {
                    problems.Add("says it was applied, but nothing is different");
                }

                var again = await engine.ApplyAsync(tweak);
                if (!again.Succeeded)
                {
                    problems.Add("the second time failed: " + again.Message);
                }

                var undone = await engine.RevertAsync(tweak);
                if (!undone.Succeeded)
                {
                    problems.Add("undo failed: " + undone.Message);
                }
            }

            problems.AddRange(Differences(before, await Look()));
            if (problems.Count > 0)
            {
                bad++;
                Console.WriteLine($"BAD        {tweak.Id} ({(applied.Succeeded ? "applied" : applied.Message)})");
                problems.ForEach(p => Console.WriteLine("           " + p));
            }
            else if (applied.Succeeded)
            {
                good++;
                Console.WriteLine($"good       {tweak.Id}, was {status}, {clock.ElapsedMilliseconds} ms");
            }
            else
            {
                refused++;
                Console.WriteLine($"refused    {tweak.Id}: {applied.Message}");
            }
        }

        Console.WriteLine($"ONE BY ONE: {good} good, {bad} bad, {refused} refused and left alone, {notHere} not on this Windows");
        return bad;
    }

    public static async Task<int> ApplyAllAsync()
    {
        var (engine, journal) = Open();
        using var _ = journal;
        var on = 0;
        foreach (var tweak in Offered)
        {
            var result = await engine.ApplyAsync(tweak);
            on += result.Succeeded ? 1 : 0;
            if (!result.Succeeded)
            {
                Console.WriteLine($"not on: {tweak.Id}: {result.Message}");
            }
        }

        Console.WriteLine($"ALL ON: {on} of {Offered.Count()}");
        return 0;
    }

    /// <summary>Which of the places for the news feed and the widgets this Windows protects.</summary>
    public static int Probe()
    {
        foreach (var (machine, path, name) in new[]
                 {
                     (true, @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds"),
                     (true, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests"),
                     (false, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa"),
                     (false, @"Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode"),
                 })
        {
            using var hive = machine ? Registry.LocalMachine : Registry.CurrentUser;
            var there = hive.OpenSubKey(path) is not null;
            try
            {
                using (var key = hive.CreateSubKey(path))
                {
                    var before = key.GetValue(name);
                    key.SetValue(name, 0, RegistryValueKind.DWord);
                    Console.WriteLine($"PROBE writable   {path} [{name}], was {before ?? "nothing"}");
                    if (before is null)
                    {
                        key.DeleteValue(name);
                    }
                    else
                    {
                        key.SetValue(name, before, RegistryValueKind.DWord);
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                Console.WriteLine($"PROBE protected  {path} [{name}]");
            }

            if (!there)
            {
                hive.DeleteSubKey(path, throwOnMissingSubKey: false);
            }
        }

        return 0;
    }

    /// <summary>What still has a saved original, and why it cannot be undone.</summary>
    public static async Task<int> LeftAsync()
    {
        var (engine, journal) = Open();
        using var _ = journal;
        var ids = await journal.GetTweakIdsWithBackupAsync();
        foreach (var id in ids)
        {
            var tweak = TweakCatalog.All.FirstOrDefault(t => t.Id == id);
            Console.WriteLine($"LEFT {id}: {(tweak is null ? "unknown to this version" : (await engine.RevertAsync(tweak)).Message)}");
        }

        Console.WriteLine($"{ids.Count} left");
        return ids.Count;
    }
}
