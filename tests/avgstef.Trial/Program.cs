namespace avgstef.Trial;

/// <summary>Changes Windows for real, so it refuses to run on a PC that somebody uses.</summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("AVGSTEF_TRIAL") != "this machine is thrown away" || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            Console.Error.WriteLine("This program changes Windows in many places. It runs only on the throwaway machines of the trial job.");
            return 99;
        }

        try
        {
            return args switch
            {
                ["places", var file] => Tweaks.WritePlaces(file),
                ["snapshot", var file, .. var places] => await Tweaks.SnapshotAsync(file, places),
                ["compare", var before, var after] => Tweaks.Compare(before, after),
                ["each"] => await Tweaks.EachAsync(),
                ["apply-all"] => await Tweaks.ApplyAllAsync(),
                ["probe"] => Tweaks.Probe(),
                ["left"] => await Tweaks.LeftAsync(),
#if !OLD
                ["look", var exe, var width, var height] => LongRun.Look(exe, int.Parse(width), int.Parse(height)),
                ["walk", var exe, var minutes] => LongRun.Walk(exe, int.Parse(minutes)),
                ["rest", var exe, var minutes] => LongRun.Rest(exe, int.Parse(minutes)),
                ["play", var exe, var minutes] => LongRun.Play(exe, int.Parse(minutes)),
#endif
                _ => 98,
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine("BROKEN " + ex);
            return 97;
        }
    }
}
