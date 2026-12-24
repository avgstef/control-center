using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using avgstef.Core.Gaming;
using avgstef.Core.Hud;
using avgstef.Infrastructure.Configuration;
using avgstef.Modules.Gaming;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace avgstef.Trial;

/// <summary>Runs the avgstef that people download for hours and writes down what it uses.</summary>
internal static class LongRun
{
    private static readonly string[] Areas = ["Home", "Games", "Performance", "Tune", "Measure", "Overlay", "Care", "Settings"];

    // ------------------------------------------------------------------ Walk: every page, again and again

    public static int Walk(string exe, int minutes)
    {
        using var app = Start(exe);
        var window = WaitForWindow(app);
        ShowWindow(window, 3);
        Thread.Sleep(4000);

        // The places are looked up once. Afterwards only the mouse is used, because a program that reads the window all the
        // time makes WPF build much more than a normal user would.
        var rounds = FindPages(window);
        Console.WriteLine($"{rounds.Count} pages: {string.Join("; ", rounds.Select(r => r.Name))}");
        var clock = Stopwatch.StartNew();
        var problems = rounds.Count < 30 ? 1 : 0;
        var round = 0;
        var samples = new List<Use>();
        while (clock.Elapsed.TotalMinutes < minutes)
        {
            round++;
            foreach (var (name, x, y) in rounds)
            {
                Click(x, y);
                Thread.Sleep(1700);
                SetCursorPos(x + 500, 600);
                for (var i = 0; i < 4; i++)
                {
                    mouse_event(0x0800, 0, 0, i < 2 ? -360 : 360, 0);
                    Thread.Sleep(250);
                }

                app.Refresh();
                if (app.HasExited)
                {
                    Console.WriteLine($"PROBLEM: avgstef ended on “{name}” in round {round}, code {app.ExitCode}");
                    return 1;
                }

                if (SendMessageTimeout(window, 0, 0, 0, 2, 8000, out _) == 0)
                {
                    problems++;
                    Console.WriteLine($"PROBLEM: no answer for eight seconds on “{name}” in round {round}");
                }
            }

            samples.Add(Note(app, $"round {round}", clock.Elapsed));
        }

        problems += Judge(samples);
        return Close(app, window) ? problems : problems + 1;
    }

    private static List<(string Name, int X, int Y)> FindPages(nint window)
    {
        var root = AutomationElement.FromHandle(window);
        var rounds = new List<(string Name, int X, int Y)>();
        foreach (var area in Areas)
        {
            var button = root.FindAll(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.NameProperty, area)))
                .Cast<AutomationElement>().OrderBy(e => e.Current.BoundingRectangle.Left).FirstOrDefault();
            if (button is null)
            {
                Console.WriteLine($"PROBLEM: no button “{area}” in the sidebar");
                continue;
            }

            var place = Middle(button);
            rounds.Add((area, place.X, place.Y));
            Click(place.X, place.Y);
            var top = root.Current.BoundingRectangle.Top;
            var tabs = new List<AutomationElement>();
            for (var i = 0; i < 8 && (i < 2 || tabs.Count == 0); i++)
            {
                Thread.Sleep(1300);
                tabs = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton))
                    .Cast<AutomationElement>().Where(t => !t.Current.IsOffscreen && t.Current.BoundingRectangle.Top < top + 130).ToList();
            }

            foreach (var tab in tabs)
            {
                var spot = Middle(tab);
                rounds.Add(($"{area}, {tab.Current.Name}", spot.X, spot.Y));
            }
        }

        return rounds;
    }

    // ------------------------------------------------------------------ Look: a picture of every page in a small window

    public static int Look(string exe, int width, int height)
    {
        using var app = Start(exe);
        var window = WaitForWindow(app);
        ShowWindow(window, 1);
        SetWindowPos(window, 0, 0, 0, width, height, 0x0040);
        Thread.Sleep(3000);
        var pages = FindPages(window);
        Console.WriteLine($"{pages.Count} pages at {width} by {height}");
        foreach (var (name, x, y) in pages)
        {
            Click(x, y);
            SetCursorPos(width / 2, height - 60);
            Thread.Sleep(3500);
            var last = string.Empty;
            for (var part = 1; part <= 6; part++)
            {
                var picture = Picture(width, height);
                if (picture == last)
                {
                    break;
                }

                last = picture;
                Console.WriteLine($"@@file {name.Replace(',', ' ')} {part}.jpg");
                foreach (var line in picture.Chunk(8000))
                {
                    Console.WriteLine("@@" + new string(line));
                }

                mouse_event(0x0800, 0, 0, -480, 0);
                Thread.Sleep(1200);
            }
        }

        return Close(app, window) && pages.Count > 30 ? 0 : 1;
    }

    private static string Picture(int width, int height)
    {
        using var picture = new System.Drawing.Bitmap(width, height);
        using (var graphics = System.Drawing.Graphics.FromImage(picture))
        {
            graphics.CopyFromScreen(0, 0, 0, 0, picture.Size);
        }

        using var memory = new MemoryStream();
        picture.Save(memory, System.Drawing.Imaging.ImageFormat.Jpeg);
        return Convert.ToBase64String(memory.ToArray());
    }

    // ------------------------------------------------------------------ Rest: closed to the notification area

    public static int Rest(string exe, int minutes)
    {
        SaveHud();
        using var app = Start(exe);
        var window = WaitForWindow(app);
        Thread.Sleep(20_000);
        PostMessage(window, 0x0010, 0, 0);
        Thread.Sleep(5000);
        if (app.HasExited)
        {
            Console.WriteLine("PROBLEM: avgstef ended although the overlay and widgets are on");
            return 1;
        }

        Console.WriteLine($"Window hidden: {!IsWindowVisible(window)}");
        var problems = ComesBack(exe, window);
        PostMessage(window, 0x0010, 0, 0);
        Thread.Sleep(3000);
        var clock = Stopwatch.StartNew();
        var samples = new List<Use>();
        var busy = app.TotalProcessorTime;
        while (clock.Elapsed.TotalMinutes < minutes)
        {
            Thread.Sleep(TimeSpan.FromMinutes(Math.Min(5, minutes / 10.0)));
            app.Refresh();
            if (app.HasExited)
            {
                Console.WriteLine($"PROBLEM: avgstef ended by itself, code {app.ExitCode}");
                return 1;
            }

            samples.Add(Note(app, "resting", clock.Elapsed));
        }

        var share = (app.TotalProcessorTime - busy) / clock.Elapsed * 100;
        Console.WriteLine($"Processor while resting: {share.ToString("0.0", CultureInfo.InvariantCulture)}% of one core, of {Environment.ProcessorCount} cores");
        problems += Judge(samples) + ComesBack(exe, window);
        app.Kill();
        return problems;
    }

    /// <summary>A second start must bring the hidden window back.</summary>
    private static int ComesBack(string exe, nint window)
    {
        using var second = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })!;
        var ended = second.WaitForExit(30_000);
        Thread.Sleep(4000);
        var back = IsWindowVisible(window);
        Console.WriteLine($"{(ended && back ? "" : "PROBLEM: ")}Second start ended itself: {ended}, window is back: {back}");
        return ended && back ? 0 : 1;
    }

    // ------------------------------------------------------------------ Play: a game starts and ends, sometimes avgstef is ended hard

    public static int Play(string exe, int minutes)
    {
        const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        var game = MakeGame();
        SaveHud();
        var paths = new AppPaths();
        paths.EnsureDirectoriesExist();
        new GamingConfigStore(paths, NullLogger<GamingConfigStore>.Instance).Save(new GamingConfig
        {
            BoostEnabled = true,
            PauseWindowsUpdate = true,
            CustomGames = [new CustomGame { Name = "Trial game", ExecutablePath = game }],
        });
        Run("powercfg.exe", $"/setactive {Balanced}");
        var before = (Plan: Plan(), Pause: Pause());
        Console.WriteLine($"Before: plan {before.Plan}, update pause “{before.Pause}”");

        var app = Start(exe);
        WaitForWindow(app);
        Thread.Sleep(15_000);
        var clock = Stopwatch.StartNew();
        var samples = new List<Use>();
        int problems = 0, round = 0, hard = 0;
        void Check(bool good, string what)
        {
            if (!good)
            {
                problems++;
                Console.WriteLine($"PROBLEM in round {round}: {what}. Plan {Plan()}, update pause “{Pause()}”");
            }
        }

        while (clock.Elapsed.TotalMinutes < minutes)
        {
            round++;
            using var playing = Process.Start(new ProcessStartInfo(game) { UseShellExecute = false })!;
            Check(WaitFor(() => Plan() != before.Plan && Pause() != before.Pause, 30), "Game Boost did not start");
            Thread.Sleep(20_000);
            if (round % 3 == 0)
            {
                // As if the PC lost power or avgstef crashed in the middle of a game.
                hard++;
                app.Kill();
                app.WaitForExit();
                playing.Kill();
                Thread.Sleep(2000);
                Check(Plan() != before.Plan, "the power plan came back without avgstef; the trial proves nothing");
                app.Dispose();
                app = Start(exe);
                WaitForWindow(app);
                Check(WaitFor(() => Plan() == before.Plan && Pause() == before.Pause, 60), "after a hard end the old values did not come back");
                Thread.Sleep(10_000);
            }
            else
            {
                playing.Kill();
                Check(WaitFor(() => Plan() == before.Plan && Pause() == before.Pause, 45), "after the game the old values did not come back");
                Thread.Sleep(8000);
            }

            app.Refresh();
            Check(!app.HasExited, "avgstef ended by itself");
            if (app.HasExited)
            {
                return problems;
            }

            if (round % 3 == 2)
            {
                samples.Add(Note(app, $"game {round}", clock.Elapsed));
            }
        }

        var reports = new GameSessionStore(paths, NullLogger<GameSessionStore>.Instance).All;
        Console.WriteLine($"{round} games, {hard} of them with a hard end of avgstef, {reports.Count} session reports (50 are kept)");
        app.Kill();
        return problems;
    }

    private static string MakeGame()
    {
        var folder = Directory.CreateDirectory(@"C:\Trial game").FullName;
        var source = Path.Combine(folder, "game.cs");
        var exe = Path.Combine(folder, "trialgame.exe");
        File.WriteAllText(source, "class G { [System.STAThread] static void Main() { System.Windows.Forms.Application.Run(new System.Windows.Forms.Form { Text = \"Trial game\" }); } }");
        var compiler = Directory.GetFiles(@"C:\Windows\Microsoft.NET", "csc.exe", SearchOption.AllDirectories).Last();
        Run(compiler, $"/nologo /target:winexe /out:\"{exe}\" \"{source}\"");
        return File.Exists(exe) ? exe : throw new InvalidOperationException("The trial game could not be built.");
    }

    private static string Plan() => Run("powercfg.exe", "/getactivescheme").Split(' ').FirstOrDefault(w => Guid.TryParse(w, out _)) ?? "unknown";

    private static string Pause()
    {
        using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
        return string.Join(", ", new[] { "PauseUpdatesStartTime", "PauseFeatureUpdatesStartTime", "PauseQualityUpdatesStartTime", "PauseUpdatesExpiryTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesEndTime" }
            .Select(n => key?.GetValue(n)?.ToString() ?? "-"));
    }

    // ------------------------------------------------------------------ Shared

    private static void SaveHud()
    {
        var paths = new AppPaths();
        paths.EnsureDirectoriesExist();
        new HudConfigStore(paths, NullLogger<HudConfigStore>.Instance).Update(hud =>
        {
            hud.Overlay.Enabled = true;
            hud.Overlay.Metrics = [.. Enum.GetValues<OverlayMetric>()];
            hud.Crosshair.Enabled = true;
            foreach (var id in WidgetIds.All)
            {
                hud.Widget(id).Enabled = true;
            }
        });
    }

    private sealed record Use(TimeSpan At, double Memory, int Handles, int Threads, int Drawing, int Windows);

    private static Use Note(Process app, string what, TimeSpan at)
    {
        app.Refresh();
        var use = new Use(at, app.PrivateMemorySize64 / 1048576.0, app.HandleCount, app.Threads.Count, GetGuiResources(app.Handle, 0), GetGuiResources(app.Handle, 1));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{at:h\\:mm\\:ss}  {what,-10}  {use.Memory,6:0} MB  {use.Handles,5} handles  {use.Threads,3} threads  {use.Drawing,4} GDI  {use.Windows,4} USER  {app.TotalProcessorTime.TotalSeconds,7:0} s processor"));
        return use;
    }

    /// <summary>Compares the second quarter with the last one, so the first loading of everything does not count.</summary>
    private static int Judge(List<Use> samples)
    {
        if (samples.Count < 8)
        {
            Console.WriteLine("Too short to say whether something grows.");
            return 0;
        }

        var quarter = samples.Count / 4;
        var early = samples.Skip(quarter).Take(quarter).ToList();
        var late = samples.TakeLast(quarter).ToList();
        var hours = (late.Average(s => s.At.TotalHours) - early.Average(s => s.At.TotalHours));
        var problems = 0;
        void Compare(string name, Func<Use, double> of, double allowed)
        {
            var (a, b) = (early.Average(of), late.Average(of));
            var grows = b > a * allowed && b - a > 20;
            problems += grows ? 1 : 0;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{(grows ? "PROBLEM: grows" : "steady")}  {name}: {a:0} early, {b:0} late, {(b - a) / hours:+0.0;-0.0} per hour"));
        }

        Compare("memory in MB", s => s.Memory, 1.15);
        Compare("handles", s => s.Handles, 1.15);
        Compare("threads", s => s.Threads, 1.3);
        Compare("GDI objects", s => s.Drawing, 1.15);
        Compare("USER objects", s => s.Windows, 1.15);
        return problems;
    }

    private static Process Start(string exe) => Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false }) ?? throw new InvalidOperationException("avgstef did not start.");

    private static nint WaitForWindow(Process app)
    {
        for (var i = 0; i < 120; i++)
        {
            Thread.Sleep(500);
            app.Refresh();
            if (app.HasExited)
            {
                throw new InvalidOperationException($"avgstef ended while it started, code {app.ExitCode}.");
            }

            // The overlay and the widgets are windows as well, but they are small or have no minimize button.
            nint found = 0;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner == app.Id && IsWindowVisible(window) && (GetWindowLong(window, -16) & 0x20000) != 0 && GetWindowRect(window, out var place) && place.Right - place.Left > 700)
                {
                    found = window;
                }

                return found == 0;
            }, 0);
            if (found != 0)
            {
                Thread.Sleep(3000);
                return found;
            }
        }

        throw new InvalidOperationException("avgstef showed no window within a minute.");
    }

    private static bool Close(Process app, nint window)
    {
        PostMessage(window, 0x0010, 0, 0);
        var closed = app.WaitForExit(20_000);
        Console.WriteLine(closed ? $"Closed when asked, code {app.ExitCode}" : "PROBLEM: did not close within twenty seconds");
        return closed;
    }

    private static bool WaitFor(Func<bool> ready, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            if (ready())
            {
                return true;
            }

            Thread.Sleep(1000);
        }

        return ready();
    }

    private static string Run(string program, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })!;
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text;
    }

    private static (int X, int Y) Middle(AutomationElement element)
    {
        var r = element.Current.BoundingRectangle;
        return ((int)(r.Left + (r.Width / 2)), (int)(r.Top + (r.Height / 2)));
    }

    private static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(60);
        mouse_event(0x0002, 0, 0, 0, 0);
        Thread.Sleep(40);
        mouse_event(0x0004, 0, 0, 0, 0);
    }

    private delegate bool WindowSeen(nint window, nint extra);

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowSeen seen, nint extra);

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Place place);

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int x, int y, int data, nuint extra);

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int how);

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")] private static extern int GetGuiResources(nint process, int which);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static extern nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint wait, out nint result);
}
