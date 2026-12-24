namespace avgstef.Core.Crashes;

/// <summary>One entry of the Windows event log, reduced to what is needed here.</summary>
/// <param name="Data">The values in the order Windows wrote them, with their name when they have one.</param>
public sealed record WindowsEvent(string Source, int Id, DateTimeOffset At, IReadOnlyList<(string? Name, string Value)> Data)
{
    public string? this[string name] => Data.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)).Value;

    public string? Value(int index) => index < Data.Count ? Data[index].Value : null;
}

public enum CrashKind
{
    /// <summary>The PC stopped with a blue screen.</summary>
    BlueScreen,

    /// <summary>The PC went off without Windows being able to say why.</summary>
    SuddenEnd,

    /// <summary>The graphics driver was restarted while the PC went on.</summary>
    GraphicsReset,

    /// <summary>The hardware reported an error.</summary>
    Hardware,

    /// <summary>A program crashed.</summary>
    Program,

    /// <summary>A program stopped answering.</summary>
    Hang,
}

/// <summary>One crash with everything that belongs to it.</summary>
/// <param name="Recorded">What Windows wrote down. Facts only.</param>
/// <param name="Suspects">What is usually behind it. A likelihood, and empty when nothing can be said.</param>
/// <param name="Program">The name of the program's file, for the kinds that have one.</param>
/// <param name="ProgramPath">Its full path when Windows wrote it down.</param>
/// <param name="Count">How often the same thing happened that day.</param>
public sealed record Crash(CrashKind Kind, DateTimeOffset At, string Title, IReadOnlyList<string> Recorded, IReadOnlyList<Suspect> Suspects, string? Program = null, string? ProgramPath = null, int Count = 1);

/// <summary>Turns the entries of the Windows event log into crashes. Entries that belong to the same crash become one.</summary>
public static class CrashReader
{
    private const string KernelPower = "Microsoft-Windows-Kernel-Power";
    private const string BugCheck = "Microsoft-Windows-WER-SystemErrorReporting";
    private const string Whea = "Microsoft-Windows-WHEA-Logger";

    public static IReadOnlyList<Crash> Read(IEnumerable<WindowsEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var all = events.OrderBy(e => e.At).ToList();
        var crashes = new List<Crash>();
        crashes.AddRange(Ends(all));
        crashes.AddRange(Grouped(all.Where(e => e.Source is "Display" && e.Id == 4101 || e.Source is "nvlddmkm" && e.Id is 13 or 14 or 153), GraphicsReset));
        crashes.AddRange(Grouped(all.Where(e => e.Source == Whea && e.Id is 1 or 17 or 18 or 19 or 20 or 47), Hardware));
        crashes.AddRange(all.Where(e => e.Source == "Application Error" && e.Id == 1000).Select(Program).OfType<Crash>()
            .Concat(all.Where(e => e.Source == "Application Hang" && e.Id == 1002).Select(Hang).OfType<Crash>())
            .GroupBy(c => (c.Kind, c.Program?.ToUpperInvariant(), c.At.LocalDateTime.Date, string.Join('|', c.Recorded)))
            .Select(g => g.MaxBy(c => c.At)! with { Count = g.Count() }));
        return crashes.OrderByDescending(c => c.At).ToList();
    }

    /// <summary>The blue screen is written down at the next start, right beside the entry about the unexpected end.</summary>
    private static IEnumerable<Crash> Ends(List<WindowsEvent> all)
    {
        var screens = all.Where(e => e.Source == BugCheck && e.Id == 1001).ToList();
        var used = new HashSet<WindowsEvent>();
        foreach (var end in all.Where(e => e.Source == KernelPower && e.Id == 41))
        {
            var screen = screens.FirstOrDefault(s => !used.Contains(s) && (s.At - end.At).Duration() < TimeSpan.FromMinutes(10));
            if (screen is not null)
            {
                used.Add(screen);
            }

            var code = Number(end["BugcheckCode"]) is { } c and not 0 ? c : screen is null ? 0 : CodeOf(screen);
            if (code != 0)
            {
                yield return BlueScreen(end.At, code);
                continue;
            }

            var held = Number(end["PowerButtonTimestamp"]) is not (null or 0) || Number(end["LongPowerButtonPressDetected"]) is not (null or 0) || string.Equals(end["LongPowerButtonPressDetected"], "true", StringComparison.OrdinalIgnoreCase);
            yield return held
                ? new Crash(CrashKind.SuddenEnd, end.At, "The PC was switched off with its button", ["Windows was not shut down. The power button was held until the PC went off."], [])
                : new Crash(CrashKind.SuddenEnd, end.At, "The PC went off without a warning",
                    ["Windows was not shut down, and it could not write down a reason. This also happens after a power cut or when the PC froze completely."], [Suspect.Power, Suspect.Processor]);
        }

        foreach (var screen in screens.Where(s => !used.Contains(s)))
        {
            yield return BlueScreen(screen.At, CodeOf(screen));
        }
    }

    private static Crash BlueScreen(DateTimeOffset at, uint code)
    {
        var fact = CrashBook.StopCode(code);
        return new Crash(CrashKind.BlueScreen, at, "Blue screen", [$"Windows stopped with the code {CrashBook.Hex(code)}.", fact?.Text ?? "avgstef does not know this code."], fact?.Suspects ?? []);
    }

    private static uint CodeOf(WindowsEvent screen)
    {
        // The first value reads "0x00000116 (0xffff..., ...)".
        var text = screen.Data.Select(d => d.Value).FirstOrDefault(v => v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        return Number(text.Split(' ')[0]) ?? 0;
    }

    private static IEnumerable<Crash> Grouped(IEnumerable<WindowsEvent> events, Func<IReadOnlyList<WindowsEvent>, Crash> make)
        => events.GroupBy(e => e.At.LocalDateTime.Date).Select(g => make(g.OrderBy(e => e.At).ToList()));

    private static Crash GraphicsReset(IReadOnlyList<WindowsEvent> day) => new(CrashKind.GraphicsReset, day[^1].At, "The graphics driver stopped for a moment",
        [day.Any(e => e.Source == "Display") ? "Windows restarted the graphics driver because the card did not answer in time." : "NVIDIA’s driver reported errors of the graphics card."],
        [Suspect.GraphicsDriver, Suspect.Power], Count: day.Count);

    private static Crash Hardware(IReadOnlyList<WindowsEvent> day)
    {
        var serious = day.Any(e => e.Id is 1 or 18 or 20);
        return new Crash(CrashKind.Hardware, day[^1].At, serious ? "The hardware reported an error" : "The hardware corrected errors",
            [serious ? "The processor, the memory or a connected card reported an error it could not correct." : "The PC corrected them itself and went on. A few are harmless; many a day are a sign."],
            serious ? [Suspect.Processor, Suspect.Memory, Suspect.Power] : [Suspect.Memory, Suspect.Processor], Count: day.Count);
    }

    private static Crash? Program(WindowsEvent e)
    {
        // Name, version, time stamp, module, version, time stamp, code, offset, process, start time, path of the program, path of the module.
        var name = e["AppName"] ?? e.Value(0);
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var module = e["ModuleName"] ?? e.Value(3);
        var code = Number("0x" + (e["ExceptionCode"] ?? e.Value(6))?.Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)) ?? 0;
        var fact = CrashBook.ProgramCode(code);
        var owner = CrashBook.Module(module);
        var recorded = new List<string> { $"{fact?.Text ?? "The program stopped with an error."} Code {CrashBook.Hex(code)}." };
        if (owner is { } known)
        {
            recorded.Add($"It happened in {module}, which belongs to {known.Name}.");
        }
        else if (!string.IsNullOrWhiteSpace(module) && !string.Equals(module, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            recorded.Add(string.Equals(module, name, StringComparison.OrdinalIgnoreCase) ? "It happened in the program’s own file." : $"It happened in {module}.");
        }

        var suspects = (owner is { } o ? new[] { o.Suspect } : []).Concat(fact?.Suspects ?? []).Distinct().ToList();
        return new Crash(CrashKind.Program, e.At, $"{Plain(name)} crashed", recorded, suspects, name, e["AppPath"] ?? e.Value(10));
    }

    private static Crash? Hang(WindowsEvent e)
    {
        var name = e["AppName"] ?? e.Value(0);
        return string.IsNullOrWhiteSpace(name) ? null
            : new Crash(CrashKind.Hang, e.At, $"{Plain(name)} stopped answering", ["Windows closed the program because it did not answer any more."], [], name, e["AppPath"] ?? e.Value(5));
    }

    private static string Plain(string file) => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;

    private static uint? Number(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        text = text.Trim();
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? ulong.TryParse(text[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex) ? (uint)(hex & 0xFFFFFFFF) : null
            : ulong.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? (uint)Math.Min(number, uint.MaxValue) : null;
    }
}
