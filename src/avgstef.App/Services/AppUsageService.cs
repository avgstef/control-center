using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using avgstef.Core.Gaming;

namespace avgstef.App.Services;

/// <summary>What one app uses right now, added up over all of its processes.</summary>
public sealed record AppUsage(string ProcessName, string Name, double? CpuPercent, long MemoryBytes, bool CanClose);

/// <summary>Finds the apps that use the most, so the answer to "what is slowing my PC down" is on the first page.</summary>
public sealed class AppUsageService
{
    private static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Memory Compression", "Secure System", "svchost", "csrss", "smss", "wininit", "services", "lsass", "winlogon", "fontdrvhost", "avgstef",
    };

    private readonly Dictionary<int, TimeSpan> _processorTime = [];
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private long _measured;

    /// <summary>Reads all processes. Processor load needs two calls; the first one reports zero.</summary>
    public IReadOnlyList<AppUsage> Measure(int count)
    {
        if (Demo.Film.IsOn)
        {
            return [.. Demo.Film.Apps.Take(count)];
        }

        var elapsed = _measured == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(_measured);
        _measured = Stopwatch.GetTimestamp();
        var apps = new Dictionary<string, (double Seconds, long Memory, bool Known)>(StringComparer.OrdinalIgnoreCase);
        var alive = new HashSet<int>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var name = process.ProcessName;
                    if (Hidden.Contains(name))
                    {
                        continue;
                    }

                    alive.Add(process.Id);
                    double seconds = 0;
                    var known = true;
                    try
                    {
                        var total = process.TotalProcessorTime;
                        seconds = _processorTime.TryGetValue(process.Id, out var before) ? Math.Max(0, (total - before).TotalSeconds) : 0;
                        _processorTime[process.Id] = total;
                    }
                    catch (Win32Exception)
                    {
                        // Runs with more rights than avgstef: Windows shows its memory but not its processor time.
                        known = false;
                    }

                    var sum = apps.GetValueOrDefault(name);
                    apps[name] = (sum.Seconds + seconds, sum.Memory + process.WorkingSet64, sum.Known || known);
                    if (!_names.ContainsKey(name))
                    {
                        _names[name] = FriendlyName(process, name);
                    }
                }
                catch (InvalidOperationException)
                {
                    // Closed while being read.
                }
            }
        }

        foreach (var gone in _processorTime.Keys.Where(id => !alive.Contains(id)).ToList())
        {
            _processorTime.Remove(gone);
        }

        var memory = Math.Max(1, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        return apps
            .Select(a => (Name: a.Key, a.Value.Memory, Load: !a.Value.Known ? (double?)null
                : elapsed > TimeSpan.Zero ? Math.Min(100, a.Value.Seconds / elapsed.TotalSeconds / Environment.ProcessorCount * 100) : 0))
            .OrderByDescending(a => Math.Max((a.Load ?? 0) / 100, (double)a.Memory / memory))
            .Take(count)
            .Select(a => new AppUsage(a.Name, _names.GetValueOrDefault(a.Name, a.Name), a.Load, a.Memory, !GamingRules.IsProtectedProcess(a.Name) && HasWindow(a.Name)))
            .ToList();
    }

    /// <summary>Only apps with a window can be asked to close.</summary>
    private static bool HasWindow(string name)
    {
        var found = false;
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    found = found || process.MainWindowHandle != IntPtr.Zero;
                }
                catch (InvalidOperationException)
                {
                    // Closed while being read.
                }
            }
        }

        return found;
    }

    private static string FriendlyName(Process process, string name)
    {
        try
        {
            if (process.MainModule?.FileVersionInfo.FileDescription is { Length: > 1 and <= 48 } description && !string.IsNullOrWhiteSpace(description))
            {
                return description.Trim();
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException or NotSupportedException)
        {
        }

        return name;
    }
}
