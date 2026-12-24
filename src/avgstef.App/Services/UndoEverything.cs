using System.IO;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Persistence;
using avgstef.Modules.Optimization;
using avgstef.WindowsIntegration.Optimization;
using avgstef.WindowsIntegration.RegistryAccess;
using avgstef.WindowsIntegration.Software;
using avgstef.WindowsIntegration.SystemInfo;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.App.Services;

/// <summary>
/// Takes back every tweak without opening avgstef. The uninstaller uses it, because after an uninstall nobody else knows
/// the original values.
/// </summary>
internal static class UndoEverything
{
    /// <summary><c>avgstef.exe --undo-everything</c>, or with <c>check</c> to only ask whether there is something to undo.</summary>
    public const string Argument = "--undo-everything";

    public const int NothingLeft = 0;
    public const int SomethingLeft = 1;
    public const int NotReadable = 2;

    public static int Run(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var onlyCheck = arguments.Contains("check", StringComparer.OrdinalIgnoreCase);
        try
        {
            // Without a synchronization context, so waiting here cannot block the work.
            return Task.Run(() => RunAsync(new AppPaths(), onlyCheck)).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine(ex.Message);
            return NotReadable;
        }
    }

    private static async Task<int> RunAsync(AppPaths paths, bool onlyCheck)
    {
        if (!File.Exists(Path.Combine(paths.ApplicationDataDirectory, SqliteOperationHistoryStore.DatabaseFileName)))
        {
            return NothingLeft;
        }

        using var journal = new SqliteChangeJournal(paths, NullLogger<SqliteChangeJournal>.Instance);
        var engine = new TweakEngine(new WindowsRegistryAccess(), journal, new WindowsSystemInfoProvider(NullLogger<WindowsSystemInfoProvider>.Instance),
            NullLogger<TweakEngine>.Instance, TimeProvider.System, new WindowsSystemActionRunner(new ProcessRunner(), NullLogger<WindowsSystemActionRunner>.Instance));
        var reset = new TweakReset(engine, journal);
        if (!onlyCheck)
        {
            foreach (var step in await reset.UndoAsync())
            {
                Console.WriteLine($"{(step.Result.Succeeded ? "ok" : "failed")}: {step.Name}: {step.Result.Message}");
            }
        }

        return await reset.CountAsync() == 0 ? NothingLeft : SomethingLeft;
    }
}
