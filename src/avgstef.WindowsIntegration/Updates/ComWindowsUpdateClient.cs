using System.Runtime.InteropServices;
using avgstef.Core.Updates;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace avgstef.WindowsIntegration.Updates;

/// <summary>
/// Asks the Windows Update Agent (Microsoft.Update.Session) what is pending and what was installed. Read-only:
/// avgstef never downloads, installs or hides Windows updates and never restarts the PC; installing happens in
/// Windows Update itself. Calls run on their own STA thread because the agent is a COM component.
/// </summary>
public sealed class ComWindowsUpdateClient : IWindowsUpdateClient
{
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromMinutes(5);
    private readonly ILogger<ComWindowsUpdateClient> _logger;

    public ComWindowsUpdateClient(ILogger<ComWindowsUpdateClient> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<WindowsUpdateScan> SearchAsync(CancellationToken cancellationToken = default)
        => RunOnStaAsync(() =>
        {
            dynamic session = CreateSession();
            dynamic searcher = session.CreateUpdateSearcher();
            searcher.Online = true;
            dynamic result = searcher.Search("IsInstalled=0 and IsHidden=0");
            var items = new List<WindowsUpdateItem>();
            dynamic updates = result.Updates;
            int count = updates.Count;
            for (var i = 0; i < count; i++)
            {
                dynamic update = updates.Item(i);
                items.Add(new WindowsUpdateItem(
                    (string)update.Title,
                    (int)update.Type == 2 ? WindowsUpdateKind.Driver : WindowsUpdateKind.Software,
                    (string?)(update.MsrcSeverity as string),
                    (long)Convert.ToInt64(update.MaxDownloadSize, System.Globalization.CultureInfo.InvariantCulture),
                    (List<string>)ReadStrings(update.KBArticleIDs),
                    (List<string>)ReadCategories(update.Categories),
                    (int)update.InstallationBehavior.RebootBehavior != 0,
                    (bool)update.IsDownloaded));
            }

            _logger.LogInformation("Windows Update reports {Count} pending update(s)", items.Count);
            return new WindowsUpdateScan(items, DateTimeOffset.Now);
        }, SearchTimeout, cancellationToken);

    public Task<IReadOnlyList<UpdateHistoryEntry>> GetHistoryAsync(int maxCount, CancellationToken cancellationToken = default)
        => RunOnStaAsync<IReadOnlyList<UpdateHistoryEntry>>(() =>
        {
            dynamic session = CreateSession();
            dynamic searcher = session.CreateUpdateSearcher();
            int total = searcher.GetTotalHistoryCount();
            var entries = new List<UpdateHistoryEntry>();
            if (total == 0)
            {
                return entries;
            }

            dynamic history = searcher.QueryHistory(0, Math.Min(total, maxCount));
            int count = history.Count;
            for (var i = 0; i < count; i++)
            {
                dynamic entry = history.Item(i);
                string? title = entry.Title as string;
                if (string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }

                entries.Add(new UpdateHistoryEntry(
                    new DateTimeOffset(DateTime.SpecifyKind((DateTime)entry.Date, DateTimeKind.Utc)).ToLocalTime(),
                    title,
                    (int)entry.ResultCode switch
                    {
                        1 => UpdateHistoryResult.InProgress,
                        2 => UpdateHistoryResult.Succeeded,
                        3 => UpdateHistoryResult.SucceededWithErrors,
                        4 => UpdateHistoryResult.Failed,
                        5 => UpdateHistoryResult.Aborted,
                        _ => UpdateHistoryResult.Unknown,
                    },
                    (int)entry.Operation == 2));
            }

            return entries;
        }, TimeSpan.FromMinutes(1), cancellationToken);

    public bool IsRestartPending()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            return key is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            _logger.LogDebug(ex, "Could not check for a pending restart");
            return false;
        }
    }

    private static object CreateSession()
    {
        var type = Type.GetTypeFromProgID("Microsoft.Update.Session")
                   ?? throw new InvalidOperationException("The Windows Update Agent is not available on this PC.");
        return Activator.CreateInstance(type) ?? throw new InvalidOperationException("Windows Update could not be started.");
    }

    private static List<string> ReadStrings(dynamic collection)
    {
        var list = new List<string>();
        int count = collection.Count;
        for (var i = 0; i < count; i++)
        {
            list.Add("KB" + (string)collection.Item(i));
        }

        return list;
    }

    private static List<string> ReadCategories(dynamic collection)
    {
        var list = new List<string>();
        int count = collection.Count;
        for (var i = 0; i < count; i++)
        {
            list.Add((string)collection.Item(i).Name);
        }

        return list;
    }

    private Task<T> RunOnStaAsync<T>(Func<T> work, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.TrySetResult(work());
            }
            catch (Exception ex)
            {
                // This is the boundary of a dedicated thread: every failure must reach the awaiting caller,
                // or the thread would take the whole app down. Callers receive InvalidOperationException.
                _logger.LogWarning(ex, "Windows Update query failed");
                completion.TrySetException(new InvalidOperationException(Describe(ex), ex));
            }
        })
        {
            IsBackground = true,
            Name = "avgstef Windows Update query",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        // A Windows Update search cannot be interrupted; on timeout or cancel avgstef stops waiting and the search ends on its own.
        return completion.Task.WaitAsync(timeout, cancellationToken);
    }

    private static string Describe(Exception ex) => ex is COMException com
        ? com.HResult switch
        {
            unchecked((int)0x8024402C) or unchecked((int)0x80072EE2) or unchecked((int)0x80072EFD) => "Windows Update could not reach Microsoft. Check your internet connection.",
            unchecked((int)0x8024001E) => "Windows Update is shutting down or restarting. Try again in a minute.",
            unchecked((int)0x80070422) => "The Windows Update service is turned off. avgstef will not turn it on for you; you can start it in Services.",
            _ => $"Windows Update reported error 0x{com.HResult:X8}.",
        }
        : ex.Message;
}
