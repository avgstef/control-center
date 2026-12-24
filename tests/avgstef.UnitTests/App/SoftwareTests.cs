using System.Globalization;
using System.Windows;
using avgstef.App.Converters;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Notifications;
using avgstef.Core.Software;
using avgstef.Infrastructure.Configuration;
using avgstef.Infrastructure.Persistence;
using avgstef.Infrastructure.Software;
using avgstef.UnitTests.Fakes;
using avgstef.WindowsIntegration.Software;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.App;

public sealed class FakeWinGetClient : IWinGetClient
{
    public string? Version { get; set; } = "v1.9.25200";

    public List<WinGetPackage> Catalog { get; } =
    [
        new("Mozilla Firefox", "Mozilla.Firefox", "133.0", null, "winget"),
        new("VLC media player", "VideoLAN.VLC", "3.0.21", null, "winget"),
    ];

    public HashSet<string> InstalledIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<WinGetPackage> Upgrades { get; } = [];

    public int NextExitCode { get; set; }

    /// <summary>When false, the operation "succeeds" but nothing changes, to test verification.</summary>
    public bool ApplyChanges { get; set; } = true;

    public TaskCompletionSource? Gate { get; set; }

    public Exception? ListError { get; set; }

    public int Lists { get; set; }

    public Action? OnOperation { get; set; }

    public List<(SoftwareOperationKind Kind, string Id)> Operations { get; } = [];

    public Task<string?> GetVersionAsync(CancellationToken cancellationToken = default) => Task.FromResult(Version);

    public Task<IReadOnlyList<WinGetPackage>> SearchAsync(string query, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<WinGetPackage>>(Catalog.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList());

    public Task<IReadOnlyList<WinGetPackage>> ListInstalledAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<WinGetPackage>>(Catalog.Where(p => InstalledIds.Contains(p.Id)).ToList());

    public Task<IReadOnlyList<WinGetPackage>> ListUpgradesAsync(CancellationToken cancellationToken = default)
        => Lists++ >= 0 && ListError is { } error ? Task.FromException<IReadOnlyList<WinGetPackage>>(error) : Task.FromResult<IReadOnlyList<WinGetPackage>>(Upgrades.ToList());

    public Task<bool?> IsInstalledAsync(string packageId, CancellationToken cancellationToken = default)
        => Task.FromResult<bool?>(InstalledIds.Contains(packageId));

    public async Task<WinGetCommandResult> RunOperationAsync(SoftwareOperationKind kind, WinGetPackage package, IProgress<string>? progress, CancellationToken cancellationToken = default)
    {
        Operations.Add((kind, package.Id));
        OnOperation?.Invoke();
        progress?.Report("Downloading…");
        if (Gate is not null)
        {
            await Gate.Task.WaitAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (NextExitCode == 0 && ApplyChanges)
        {
            switch (kind)
            {
                case SoftwareOperationKind.Install:
                    InstalledIds.Add(package.Id);
                    break;
                case SoftwareOperationKind.Uninstall:
                    InstalledIds.Remove(package.Id);
                    break;
                default:
                    Upgrades.RemoveAll(u => u.Id == package.Id);
                    break;
            }
        }

        return new WinGetCommandResult(NextExitCode, string.Empty);
    }
}

public sealed class NoIcons : IAppIconProvider
{
    public Dictionary<string, string> Paths { get; } = [];

    public Task<string?> GetIconPathAsync(CatalogApp app, CancellationToken cancellationToken = default)
        => Task.FromResult(Paths.TryGetValue(app.Id, out var path) ? path : null);
}

public sealed class InMemoryHistoryStore : IOperationHistoryStore
{
    public List<SoftwareOperationRecord> Records { get; } = [];

    public Task AddAsync(SoftwareOperationRecord record, CancellationToken cancellationToken = default)
    {
        Records.Add(record with { Id = Records.Count + 1 });
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SoftwareOperationRecord>> GetRecentAsync(int limit, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SoftwareOperationRecord>>(Records.AsEnumerable().Reverse().Take(limit).ToList());
}

public sealed class AutoConfirmation(bool answer = true) : IConfirmationService
{
    public List<string> Titles { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false)
    {
        Titles.Add(title);
        return Task.FromResult(answer);
    }
}

public class WinGetTableParserTests
{
    /// <summary>Builds a WinGet-style table: columns padded to a common width, a dashed separator, optional footer.</summary>
    private static string Table(string[] header, string[][] rows, string prefix = "", string footer = "")
    {
        var widths = Enumerable.Range(0, header.Length)
            .Select(c => Math.Max(header[c].Length, rows.Max(r => c < r.Length ? r[c].Length : 0)) + 1)
            .ToArray();
        string Line(string[] cells) => string.Concat(cells.Select((cell, c) => c == cells.Length - 1 ? cell : cell.PadRight(widths[c]))).TrimEnd();
        var lines = new List<string> { prefix + Line(header), new string('-', widths.Sum()) };
        lines.AddRange(rows.Select(Line));
        if (footer.Length > 0)
        {
            lines.Add(footer);
        }

        return string.Join("\r\n", lines) + "\r\n";
    }

    private static readonly string SearchOutput = Table(
        ["Name", "Id", "Version", "Match", "Source"],
        [
            ["Mozilla Firefox", "Mozilla.Firefox", "133.0", "", "winget"],
            ["Firefox Nightly", "Mozilla.Firefox.Nightly", "135.0a1", "Tag: firefox", "winget"],
            ["Waterfox", "Waterfox.Waterfox", "6.5.1", "Tag: firefox", "winget"],
        ],
        prefix: "   - \r   \\ \r");

    private static readonly string UpgradeOutput = Table(
        ["Name", "Id", "Version", "Available", "Source"],
        [
            ["Git", "Git.Git", "2.46.0", "2.47.1", "winget"],
            ["Visual Studio C…", "Microsoft.VisualStudioCode", "1.94.0", "1.96.2", "winget"],
        ],
        footer: "2 upgrades available.");

    private const string LocalizedListOutput =
        "Név                         Azonosító                       Verzió       Forrás\n" +
        "--------------------------------------------------------------------------------\n" +
        "7-Zip 24.08 (x64)           7zip.7zip                       24.08        winget\n" +
        "Valami Régi Program         ARP\\Machine\\X64\\RegiProgram     1.0\n";

    [Fact]
    public void Search_results_are_parsed_from_column_positions()
    {
        var packages = WinGetTableParser.ParseSearch(SearchOutput);

        Assert.Equal(3, packages.Count);
        Assert.Equal(new WinGetPackage("Mozilla Firefox", "Mozilla.Firefox", "133.0", null, "winget"), packages[0]);
        Assert.Equal("Waterfox.Waterfox", packages[2].Id);
        Assert.Equal("winget", packages[2].Source);
    }

    [Fact]
    public void Upgrade_table_skips_footer_and_reads_available_version()
    {
        var upgrades = WinGetTableParser.ParseUpgrades(UpgradeOutput);

        var git = Assert.Single(upgrades, u => u.Id == "Git.Git");
        Assert.Equal("2.46.0", git.Version);
        Assert.Equal("2.47.1", git.AvailableVersion);
        Assert.DoesNotContain(upgrades, u => u.Name.Contains("upgrades available", StringComparison.Ordinal));
    }

    [Fact]
    public void List_works_with_localized_headers_and_local_entries()
    {
        var installed = WinGetTableParser.ParseList(LocalizedListOutput);

        Assert.Equal(2, installed.Count);
        Assert.Equal("7zip.7zip", installed[0].Id);
        Assert.True(installed[0].IsFromRepository);
        Assert.Equal(@"ARP\Machine\X64\RegiProgram", installed[1].Id);
        Assert.False(installed[1].IsFromRepository);
    }

    [Theory]
    [InlineData("")]
    [InlineData("No package found matching input criteria.")]
    public void Output_without_a_table_gives_no_rows(string output)
        => Assert.Empty(WinGetTableParser.ParseSearch(output));

    [Theory]
    [InlineData("  ██████▒▒▒▒  2.00 MB / 5.00 MB", "██████▒▒▒▒  2.00 MB / 5.00 MB")]
    [InlineData("   - ", null)]
    [InlineData("\u001b[32mSuccessfully installed\u001b[0m", "Successfully installed")]
    public void Progress_lines_are_cleaned(string raw, string? expected)
        => Assert.Equal(expected, WinGetTableParser.ProgressLine(raw));
}

public class OperationVerifierTests
{
    [Fact]
    public void Success_requires_the_independent_check()
    {
        Assert.Equal(OperationOutcome.Succeeded, OperationVerifier.Decide(SoftwareOperationKind.Install, 0, true).Outcome);
        Assert.Equal(OperationOutcome.Failed, OperationVerifier.Decide(SoftwareOperationKind.Install, 0, false).Outcome);
        Assert.Equal(OperationOutcome.Unverified, OperationVerifier.Decide(SoftwareOperationKind.Install, 0, null).Outcome);
    }

    [Fact]
    public void Benign_codes_are_not_failures()
    {
        Assert.Equal(OperationOutcome.Succeeded, OperationVerifier.Decide(SoftwareOperationKind.Install, WinGetErrors.PackageAlreadyInstalled, true).Outcome);
        Assert.Equal(OperationOutcome.Succeeded, OperationVerifier.Decide(SoftwareOperationKind.Upgrade, WinGetErrors.UpdateNotApplicable, true).Outcome);
    }

    [Fact]
    public void Real_errors_report_the_exit_code()
    {
        var (outcome, message) = OperationVerifier.Decide(SoftwareOperationKind.Uninstall, unchecked((int)0x8A150101), true);
        Assert.Equal(OperationOutcome.Failed, outcome);
        Assert.Contains("0x8A150101", message, StringComparison.Ordinal);
    }
}

public class WinGetClientTests
{
    private sealed class ScriptedRunner(int exitCode, string output) : IProcessRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, Action<string>? onOutputLine, CancellationToken cancellationToken)
        {
            Calls.Add(arguments);
            foreach (var line in output.Split('\n'))
            {
                onOutputLine?.Invoke(line);
            }

            return Task.FromResult(new ProcessResult(exitCode, output, string.Empty));
        }
    }

    [Fact]
    public void Install_arguments_are_explicit_and_non_interactive()
    {
        var args = WinGetClient.BuildOperationArguments(SoftwareOperationKind.Install, new WinGetPackage("Git", "Git.Git", "2.47", null, "winget"));
        Assert.Equal(new[] { "install", "--id", "Git.Git", "--exact", "--silent", "--accept-package-agreements", "--source", "winget",
                             "--accept-source-agreements", "--disable-interactivity" }, args);
    }

    [Fact]
    public void Uninstall_does_not_accept_package_agreements()
    {
        var args = WinGetClient.BuildOperationArguments(SoftwareOperationKind.Uninstall, new WinGetPackage("Git", "Git.Git", "2.47", null, "winget"));
        Assert.DoesNotContain("--accept-package-agreements", args);
        Assert.DoesNotContain("--source", args);
    }

    [Fact]
    public async Task Search_passes_the_query_as_a_single_argument()
    {
        var runner = new ScriptedRunner(WinGetErrors.NoApplicationsFound, string.Empty);
        var client = new WinGetClient(runner, () => "winget.exe", NullLogger<WinGetClient>.Instance);

        var results = await client.SearchAsync("fire\" & calc");

        Assert.Empty(results);
        Assert.Contains("fire\" & calc", runner.Calls[0]);
    }

    [Fact]
    public async Task Failures_raise_a_readable_error()
    {
        var client = new WinGetClient(new ScriptedRunner(unchecked((int)0x8A15000F), string.Empty), () => "winget.exe", NullLogger<WinGetClient>.Instance);
        var ex = await Assert.ThrowsAsync<WinGetException>(() => client.ListInstalledAsync());
        Assert.Contains("0x8A15000F", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Is_installed_distinguishes_not_found_from_unknown()
    {
        Assert.False(await new WinGetClient(new ScriptedRunner(WinGetErrors.NoApplicationsFound, ""), () => "winget.exe", NullLogger<WinGetClient>.Instance).IsInstalledAsync("A.B"));
        Assert.Null(await new WinGetClient(new ScriptedRunner(5, ""), () => "winget.exe", NullLogger<WinGetClient>.Instance).IsInstalledAsync("A.B"));
    }

    [Fact]
    public async Task Control_characters_in_queries_are_rejected()
    {
        var client = new WinGetClient(new ScriptedRunner(0, ""), () => "winget.exe", NullLogger<WinGetClient>.Instance);
        await Assert.ThrowsAsync<ArgumentException>(() => client.SearchAsync("bad\nquery"));
    }
}

public class SoftwareQueueTests
{
    private static (SoftwareQueueService Queue, FakeWinGetClient WinGet, InMemoryHistoryStore History, RecordingNotificationService Notifications) Create()
    {
        var winget = new FakeWinGetClient();
        var history = new InMemoryHistoryStore();
        var notifications = new RecordingNotificationService();
        var queue = new SoftwareQueueService(winget, history, new RecordingActivityLog(), notifications,
            NullLogger<SoftwareQueueService>.Instance, TimeProvider.System);
        return (queue, winget, history, notifications);
    }

    [Fact]
    public async Task Install_is_verified_and_recorded()
    {
        var (queue, winget, history, notifications) = Create();

        var item = queue.Enqueue(SoftwareOperationKind.Install, winget.Catalog[0]);
        await queue.WhenIdle;

        Assert.Equal(QueueStatus.Succeeded, item.Status);
        var record = Assert.Single(history.Records);
        Assert.Equal(OperationOutcome.Succeeded, record.Outcome);
        Assert.Equal("Mozilla.Firefox", record.PackageId);
        Assert.Contains(notifications.Posted, n => n.Severity == NotificationSeverity.Success);
    }

    [Fact]
    public async Task Reported_success_without_effect_is_a_failure()
    {
        var (queue, winget, history, _) = Create();
        winget.ApplyChanges = false;

        var item = queue.Enqueue(SoftwareOperationKind.Install, winget.Catalog[0]);
        await queue.WhenIdle;

        Assert.Equal(QueueStatus.Failed, item.Status);
        Assert.Equal(OperationOutcome.Failed, history.Records[0].Outcome);
    }

    [Fact]
    public async Task Operations_run_one_at_a_time_in_order()
    {
        var (queue, winget, _, _) = Create();
        winget.Gate = new TaskCompletionSource();

        var first = queue.Enqueue(SoftwareOperationKind.Install, winget.Catalog[0]);
        var second = queue.Enqueue(SoftwareOperationKind.Install, winget.Catalog[1]);
        await Task.Delay(50);

        Assert.Equal(QueueStatus.Running, first.Status);
        Assert.Equal(QueueStatus.Pending, second.Status);

        winget.Gate.SetResult();
        await queue.WhenIdle;

        Assert.Equal(new[] { "Mozilla.Firefox", "VideoLAN.VLC" }, winget.Operations.Select(o => o.Id));
        Assert.Equal(QueueStatus.Succeeded, second.Status);
    }

    [Fact]
    public async Task Duplicate_requests_are_merged()
    {
        var (queue, winget, _, _) = Create();
        winget.Gate = new TaskCompletionSource();
        var a = queue.Enqueue(SoftwareOperationKind.Install, winget.Catalog[0]);
        var b = queue.Enqueue(SoftwareOperationKind.Install, winget.Catalog[0]);
        winget.Gate.SetResult();
        await queue.WhenIdle;

        Assert.Same(a, b);
        Assert.Single(queue.Items);
    }

    [Fact]
    public async Task Running_operation_can_be_cancelled()
    {
        var (queue, winget, history, _) = Create();
        winget.Gate = new TaskCompletionSource();

        var item = queue.Enqueue(SoftwareOperationKind.Install, winget.Catalog[0]);
        await Task.Delay(50);
        item.CancelCommand.Execute(null);
        await queue.WhenIdle;

        Assert.Equal(QueueStatus.Cancelled, item.Status);
        Assert.Equal(OperationOutcome.Cancelled, history.Records[0].Outcome);
    }

    [Fact]
    public async Task Update_is_verified_against_the_update_list()
    {
        var (queue, winget, history, _) = Create();
        var git = new WinGetPackage("Git", "Git.Git", "2.46.0", "2.47.1", "winget");
        winget.Upgrades.Add(git);

        var item = queue.Enqueue(SoftwareOperationKind.Upgrade, git);
        await queue.WhenIdle;

        Assert.Equal(QueueStatus.Succeeded, item.Status);
        Assert.Equal("2.47.1", history.Records[0].Version);
    }
}

public class SoftwareManagerViewModelTests
{
    private static (SoftwareManagerViewModel Vm, FakeWinGetClient WinGet, SoftwareQueueService Queue, AutoConfirmation Confirm) Create(bool confirm = true)
    {
        var winget = new FakeWinGetClient();
        var history = new InMemoryHistoryStore();
        var queue = new SoftwareQueueService(winget, history, new RecordingActivityLog(), new RecordingNotificationService(),
            NullLogger<SoftwareQueueService>.Instance, TimeProvider.System);
        var confirmation = new AutoConfirmation(confirm);
        var vm = new SoftwareManagerViewModel(winget, queue, history, confirmation, new FakeShellLauncher(),
            new NoIcons(), NullLogger<SoftwareManagerViewModel>.Instance);
        return (vm, winget, queue, confirmation);
    }

    [Fact]
    public async Task Missing_winget_is_reported_and_search_disabled()
    {
        var (vm, winget, _, _) = Create();
        winget.Version = null;

        await vm.CheckWinGetAsync();

        Assert.True(vm.IsWinGetMissing);
        vm.SearchQuery = "firefox";
        Assert.False(vm.SearchCommand.CanExecute(null));
    }

    [Fact]
    public async Task Search_then_install_selected_asks_first_and_queues()
    {
        var (vm, _, queue, confirm) = Create();
        await vm.CheckWinGetAsync();

        vm.SearchQuery = "firefox";
        await vm.SearchAsync();
        Assert.Single(vm.SearchResults);

        vm.SearchResults[0].IsSelected = true;
        Assert.Equal(1, vm.SelectedSearchCount);
        await vm.InstallSelectedCommand.ExecuteAsync(null);
        await queue.WhenIdle;

        Assert.Equal("Install Mozilla Firefox?", Assert.Single(confirm.Titles));
        Assert.Equal(SoftwareTab.Activity, vm.SelectedTab);
        Assert.Equal(QueueStatus.Succeeded, Assert.Single(queue.Items).Status);
    }

    [Fact]
    public async Task Declined_confirmation_changes_nothing()
    {
        var (vm, winget, queue, _) = Create(confirm: false);
        await vm.CheckWinGetAsync();
        vm.SearchQuery = "vlc";
        await vm.SearchAsync();

        await vm.SearchResults[0].ActionCommand.ExecuteAsync(null);

        Assert.Empty(queue.Items);
        Assert.Empty(winget.Operations);
    }

    [Fact]
    public async Task Installed_list_can_be_filtered()
    {
        var (vm, winget, _, _) = Create();
        winget.InstalledIds.Add("Mozilla.Firefox");
        winget.InstalledIds.Add("VideoLAN.VLC");
        await vm.CheckWinGetAsync();

        await vm.LoadInstalledAsync();
        Assert.Equal(2, vm.Installed.Count);

        vm.InstalledFilter = "vlc";
        Assert.Equal("VideoLAN.VLC", Assert.Single(vm.Installed).Id);
        Assert.Equal("Uninstall", vm.Installed[0].ActionText);
    }

    [Fact]
    public async Task Empty_search_shows_a_message()
    {
        var (vm, _, _, _) = Create();
        await vm.CheckWinGetAsync();
        vm.SearchQuery = "nothing-like-this";
        await vm.SearchAsync();
        Assert.Contains("No packages match", vm.Message, StringComparison.Ordinal);
    }
}

public class PopularCatalogTests
{
    private static SoftwareManagerViewModel Create(FakeWinGetClient winget, out SoftwareQueueService queue, out AutoConfirmation confirm)
    {
        var history = new InMemoryHistoryStore();
        queue = new SoftwareQueueService(winget, history, new RecordingActivityLog(), new RecordingNotificationService(),
            NullLogger<SoftwareQueueService>.Instance, TimeProvider.System);
        confirm = new AutoConfirmation();
        return new SoftwareManagerViewModel(winget, queue, history, confirm, new FakeShellLauncher(), new NoIcons(), NullLogger<SoftwareManagerViewModel>.Instance);
    }

    [Fact]
    public void Catalog_ids_are_unique_and_every_category_has_apps()
    {
        Assert.Equal(PopularApps.All.Count, PopularApps.All.Select(a => a.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(Enum.GetValues<AppCategory>(), c => Assert.Contains(PopularApps.All, a => a.Category == c));
        Assert.All(PopularApps.All, a => Assert.DoesNotContain(' ', a.Id));
    }

    [Fact]
    public void Catalog_is_shown_before_searching_and_filters_by_category()
    {
        var vm = Create(new FakeWinGetClient(), out _, out _);

        Assert.True(vm.IsShowingCatalog);
        Assert.Equal(PopularApps.All.Count, vm.CatalogItems.Count);

        vm.SelectedCategory = vm.Categories.Single(c => c.Category == AppCategory.Browsers);
        Assert.All(vm.CatalogItems, i => Assert.Equal(AppCategory.Browsers, i.App.Category));
    }

    [Fact]
    public async Task Installed_apps_are_marked_and_cannot_be_selected()
    {
        var winget = new FakeWinGetClient();
        winget.InstalledIds.Add("Mozilla.Firefox");
        var vm = Create(winget, out _, out _);

        await vm.CheckWinGetAsync();

        var firefox = vm.CatalogItems.Single(i => i.Id == "Mozilla.Firefox");
        Assert.True(firefox.IsInstalled);
        firefox.IsSelected = true;
        Assert.False(firefox.IsSelected);
    }

    [Fact]
    public async Task Selected_catalog_apps_install_together_after_one_confirmation()
    {
        var winget = new FakeWinGetClient();
        var vm = Create(winget, out var queue, out var confirm);
        await vm.CheckWinGetAsync();

        vm.CatalogItems.Single(i => i.Id == "VideoLAN.VLC").IsSelected = true;
        vm.CatalogItems.Single(i => i.Id == "7zip.7zip").IsSelected = true;
        Assert.Equal(2, vm.SelectedSearchCount);

        await vm.InstallSelectedCommand.ExecuteAsync(null);
        await queue.WhenIdle;

        Assert.Equal("Install 2 apps?", Assert.Single(confirm.Titles));
        Assert.Equal(2, winget.Operations.Count);
    }

    [Fact]
    public async Task Searching_hides_the_catalog_and_clearing_brings_it_back()
    {
        var vm = Create(new FakeWinGetClient(), out _, out _);
        await vm.CheckWinGetAsync();

        vm.SearchQuery = "firefox";
        await vm.SearchAsync();
        Assert.False(vm.IsShowingCatalog);

        vm.ClearSearchCommand.Execute(null);
        Assert.True(vm.IsShowingCatalog);
        Assert.Empty(vm.SearchResults);
    }

    [Fact]
    public async Task Icons_are_assigned_when_available_and_letters_remain_otherwise()
    {
        var winget = new FakeWinGetClient();
        var history = new InMemoryHistoryStore();
        var queue = new SoftwareQueueService(winget, history, new RecordingActivityLog(), new RecordingNotificationService(),
            NullLogger<SoftwareQueueService>.Instance, TimeProvider.System);
        var icons = new NoIcons();
        icons.Paths["VideoLAN.VLC"] = @"C:\cache\VideoLAN.VLC.png";
        var vm = new SoftwareManagerViewModel(winget, queue, history, new AutoConfirmation(), new FakeShellLauncher(), icons,
            NullLogger<SoftwareManagerViewModel>.Instance);

        await vm.LoadIconsAsync();

        Assert.Equal(@"C:\cache\VideoLAN.VLC.png", vm.CatalogItems.Single(i => i.Id == "VideoLAN.VLC").IconPath);
        Assert.Null(vm.CatalogItems.Single(i => i.Id == "7zip.7zip").IconPath);
    }

    [Fact]
    public void Avatar_colour_is_stable()
        => Assert.Equal(CatalogItemViewModel.StableHash("Git.Git"), CatalogItemViewModel.StableHash("git.git"));
}

public sealed class SqliteHistoryStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Records_round_trip_newest_first()
    {
        using var store = new SqliteOperationHistoryStore(AppPaths.ForRoot(_temp.Path), NullLogger<SqliteOperationHistoryStore>.Instance);
        var now = new DateTimeOffset(2026, 12, 10, 21, 0, 0, TimeSpan.FromHours(1));

        await store.AddAsync(new SoftwareOperationRecord(0, now, SoftwareOperationKind.Install, "Git.Git", "Git", "2.47.1", OperationOutcome.Succeeded, 0, "Installed and verified."));
        await store.AddAsync(new SoftwareOperationRecord(0, now.AddMinutes(1), SoftwareOperationKind.Uninstall, "VideoLAN.VLC", "VLC", null, OperationOutcome.Failed, -1978335231, "Failed."));

        var records = await store.GetRecentAsync(10);

        Assert.Equal(2, records.Count);
        Assert.Equal("VideoLAN.VLC", records[0].PackageId);
        Assert.Null(records[0].Version);
        Assert.Equal(-1978335231, records[0].ExitCode);
        Assert.Equal(now, records[1].Timestamp);
        Assert.True(File.Exists(store.DatabasePath));
    }
}

public class VisibilityConverterTests
{
    [Fact]
    public void Count_and_invert_are_supported()
    {
        var converter = new NullOrEmptyToCollapsedConverter();
        Assert.Equal(Visibility.Collapsed, converter.Convert(0, typeof(Visibility), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Visible, converter.Convert(3, typeof(Visibility), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Visible, converter.Convert(0, typeof(Visibility), "invert", CultureInfo.InvariantCulture));
    }
}
