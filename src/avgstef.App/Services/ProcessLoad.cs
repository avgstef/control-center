using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using avgstef.Core.Formatting;

namespace avgstef.App.Services;

/// <summary>One program and how much of the PC it uses.</summary>
/// <param name="Name">The name people know, for example "Google Chrome".</param>
public sealed record ProgramShare(string Name, double Amount);

/// <summary>Finds out which program keeps the PC busy.</summary>
public interface IProcessLoad
{
    /// <summary>The program with the most processor time over a second, in percent of the whole processor.</summary>
    Task<ProgramShare?> BusiestAsync();

    /// <summary>The program with the most memory in all of its processes, in bytes.</summary>
    Task<ProgramShare?> LargestAsync();
}

public sealed class ProcessLoad : IProcessLoad
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);

    public async Task<ProgramShare?> BusiestAsync()
    {
        var before = await Task.Run(Times).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        await Task.Delay(Window).ConfigureAwait(false);
        var after = await Task.Run(Times).ConfigureAwait(false);
        var passed = watch.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        return after
            .Where(a => before.ContainsKey(a.Key))
            .GroupBy(a => a.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProgramShare(g.Key, g.Sum(a => (a.Value.Used - before[a.Key].Used).TotalMilliseconds) / passed * 100))
            .MaxBy(p => p.Amount) is { Amount: > 0 } top ? top with { Name = Friendly(top.Name) } : null;
    }

    public Task<ProgramShare?> LargestAsync() => Task.Run(() => Each(p => (p.ProcessName, p.PrivateMemorySize64))
        .GroupBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase)
        .Select(g => new ProgramShare(g.Key, g.Sum(p => (double)p.PrivateMemorySize64)))
        .MaxBy(p => p.Amount) is { } top ? top with { Name = Friendly(top.Name) } : null);

    private static Dictionary<int, (string Name, TimeSpan Used)> Times() => Each(p => (p.Id, p.ProcessName, p.TotalProcessorTime)).ToDictionary(p => p.Id, p => (p.ProcessName, p.TotalProcessorTime));

    /// <summary>Windows does not let everybody look at every process, and one can end at any time; those are left out.</summary>
    private static List<T> Each<T>(Func<Process, T> read)
    {
        var list = new List<T>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    // 0 is what Windows calls idle.
                    if (process.Id != 0)
                    {
                        list.Add(read(process));
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }
            }
        }

        return list;
    }

    private static string Friendly(string name)
    {
        try
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.MainModule?.FileVersionInfo.FileDescription is { Length: > 2 and < 60 } text)
                    {
                        return text.Trim();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException or System.IO.IOException)
        {
        }

        return name;
    }

    internal static string Describe(ProgramShare share, bool isMemory) => isMemory
        ? $"{share.Name} uses the most, {ByteFormatter.Format((long)share.Amount)}."
        : $"{share.Name} uses the most, {share.Amount.ToString("0", CultureInfo.CurrentCulture)}% of the processor.";
}
