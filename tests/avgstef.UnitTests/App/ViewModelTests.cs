using System.Globalization;
using System.Windows.Data;
using avgstef.App.Converters;
using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Activity;
using avgstef.Core.Configuration;
using avgstef.Core.Modules;
using avgstef.Core.Notifications;
using avgstef.Core.Results;
using avgstef.Core.SystemInfo;
using avgstef.Modules;
using avgstef.UnitTests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace avgstef.UnitTests.App;

/// <summary>Builds the shell and its collaborators with fakes, mirroring the real composition root.</summary>
internal sealed class ShellHarness
{
    public ShellHarness()
    {
        Factory = new RecordingPageFactory(this);
        Navigation = new NavigationService(Catalog, Factory, NullLogger<NavigationService>.Instance);
        Monitor = new LiveMonitorService(Performance, NullLogger<LiveMonitorService>.Instance);
        NotificationCenter = new NotificationCenterViewModel(Notifications, Dispatcher);
        Shell = new ShellViewModel(Catalog, Navigation, SystemInfo, Monitor, NotificationCenter, Dispatcher, new ConfirmationService());
    }

    public ModuleCatalog Catalog { get; } = new();

    public FakeSystemInfoProvider SystemInfo { get; } = new();

    public FakePerformanceSource Performance { get; } = new();

    public FakeShellLauncher Launcher { get; } = new();

    public RecordingNotificationService Notifications { get; } = new();

    public RecordingActivityLog Activity { get; } = new();

    public ImmediateDispatcher Dispatcher { get; } = new();

    public RecordingPageFactory Factory { get; }

    public NavigationService Navigation { get; }

    public LiveMonitorService Monitor { get; }

    public NotificationCenterViewModel NotificationCenter { get; }

    public ShellViewModel Shell { get; }

    public FakeInventoryProvider InventoryProvider { get; } = new();

    public InventoryService Inventory => _inventory ??= new InventoryService(InventoryProvider);

    private InventoryService? _inventory;

    public DashboardViewModel CreateDashboard() => new(
        SystemInfo, Monitor, Activity, Launcher, Notifications,
        new FakeAppPaths(Path.GetTempPath()), Dispatcher,
        new FixedTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero)),
        Inventory,
        Navigation);

    public HardwareMonitorViewModel CreateHardwareMonitor()
        => new(Inventory, Monitor, SystemInfo, NullLogger<HardwareMonitorViewModel>.Instance);
}

internal sealed class RecordingPageFactory(ShellHarness harness) : IPageViewModelFactory
{
    private DashboardViewModel? _dashboard;

    public object Create(ModuleDescriptor module) => module.Id switch
    {
        ModuleIds.Dashboard => _dashboard ??= harness.CreateDashboard(),
        _ => new TrackingPage(module),
    };
}

internal sealed class TrackingPage(ModuleDescriptor module) : IPageLifecycle
{
    public ModuleDescriptor Module { get; } = module;

    public int NavigatedTo { get; private set; }

    public int NavigatedFrom { get; private set; }

    public void OnNavigatedTo() => NavigatedTo++;

    public void OnNavigatedFrom() => NavigatedFrom++;
}

public class NavigationTests
{
    [Fact]
    public void Initialize_opens_home_and_reads_status()
    {
        var harness = new ShellHarness();
        harness.SystemInfo.Elevated = true;

        harness.Shell.Initialize();

        Assert.Equal(ModuleIds.Home, harness.Shell.SelectedModule?.Id);
        Assert.True(harness.Shell.IsHome);
        Assert.Equal("Home", harness.Shell.CurrentTitle);
        Assert.Equal("Windows 11 Pro · 26100.2605", harness.Shell.WindowsLabel);
        Assert.Equal("Administrator", harness.Shell.PrivilegeLabel);
    }

    [Fact]
    public void Selecting_a_sidebar_item_navigates_and_runs_page_lifecycle()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();

        harness.Shell.SelectedModule = harness.Catalog.Find(ModuleIds.Software);
        var software = Assert.IsType<TrackingPage>(harness.Shell.CurrentPage);
        Assert.Equal(1, software.NavigatedTo);

        harness.Shell.SelectedModule = harness.Catalog.Find(ModuleIds.Gaming);
        Assert.Equal(1, software.NavigatedFrom);
        Assert.Equal("Games", harness.Shell.CurrentTitle);
    }

    [Fact]
    public void Dock_highlights_the_current_module_and_hides_on_home()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Shell.GoHomeCommand.Execute(null);
        Assert.True(harness.Shell.IsHome);

        harness.Shell.NavigateCommand.Execute(ModuleIds.Monitoring);

        Assert.False(harness.Shell.IsHome);
        var active = Assert.Single(harness.Shell.RailItems, n => n.IsActive);
        Assert.Equal(ModuleIds.Performance, active.Id);

        harness.Shell.OpenSettingsCommand.Execute(null);
        Assert.DoesNotContain(harness.Shell.RailItems, n => n.IsActive);
        Assert.True(harness.Shell.SettingsItem!.IsActive);
        Assert.False(harness.Shell.HasTabs);
    }

    [Fact]
    public void Unknown_module_is_ignored()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();

        Assert.False(harness.Navigation.NavigateTo("does-not-exist"));
        Assert.Equal(ModuleIds.Home, harness.Shell.SelectedModule?.Id);
    }

    [Fact]
    public void Navigating_to_the_current_module_does_not_recreate_the_page()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Navigation.NavigateTo(ModuleIds.Maintenance);
        var page = harness.Shell.CurrentPage;

        Assert.True(harness.Navigation.NavigateTo(ModuleIds.Maintenance));
        Assert.Same(page, harness.Shell.CurrentPage);
    }

    [Fact]
    public void Planned_modules_get_an_honest_planned_page()
    {
        var module = new ModuleDescriptor("future", "Future module", "Something for later.", "Icon.Sparkle", 9, ModuleAvailability.Planned, ["future"], ["One planned capability"]);
        var page = new PlannedModuleViewModel(module);

        Assert.Equal("Planned · Phase 9", page.StatusLabel);
        Assert.Contains("not available in this build", page.StatusDescription, StringComparison.Ordinal);
        Assert.NotEmpty(page.PlannedCapabilities);
    }
}

public class GlobalSearchTests
{
    [Fact]
    public void Typing_filters_modules_and_opens_the_popup()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();

        harness.Shell.SearchQuery = "driver";

        Assert.True(harness.Shell.IsSearchOpen);
        Assert.Contains(harness.Shell.SearchResults, m => m.Id == ModuleIds.Drivers);
        Assert.False(harness.Shell.HasNoSearchResults);
    }

    [Fact]
    public void Enter_opens_the_first_result_and_clears_the_search()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Shell.SearchQuery = "settings";

        harness.Shell.OpenFirstSearchResultCommand.Execute(null);

        Assert.Equal(ModuleIds.Settings, harness.Shell.SelectedModule?.Id);
        Assert.Equal(string.Empty, harness.Shell.SearchQuery);
        Assert.False(harness.Shell.IsSearchOpen);
        Assert.Empty(harness.Shell.SearchResults);
    }

    [Fact]
    public void Selecting_a_result_navigates()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Shell.SearchQuery = "debloat";

        harness.Shell.SelectedSearchResult = harness.Shell.SearchResults[0];

        Assert.Equal(ModuleIds.Debloat, harness.Shell.SelectedModule?.Id);
        Assert.Null(harness.Shell.SelectedSearchResult);
    }

    [Fact]
    public void No_match_is_reported()
    {
        var harness = new ShellHarness();
        harness.Shell.SearchQuery = "qwertyuiop";
        Assert.True(harness.Shell.HasNoSearchResults);
    }
}

public class LiveStatusTests
{
    [Fact]
    public async Task Status_chips_show_measured_values_and_never_invent_cpu()
    {
        var harness = new ShellHarness();
        harness.Performance.Samples.Enqueue(new PerformanceSample(DateTimeOffset.Now, null, new MemoryStatus(100, 25), null, BatteryStatus.NoBattery));
        harness.Performance.Samples.Enqueue(new PerformanceSample(DateTimeOffset.Now, 42.4, new MemoryStatus(100, 25), null, BatteryStatus.NoBattery));

        await harness.Monitor.SampleNowAsync();
        Assert.Equal("…", harness.Shell.CpuStatus);
        Assert.Equal("75%", harness.Shell.MemoryStatus);

        await harness.Monitor.SampleNowAsync();
        Assert.Equal("42%", harness.Shell.CpuStatus);
        Assert.Equal(new[] { 42.4 }, harness.Monitor.CpuHistory);
        Assert.Equal(2, harness.Monitor.MemoryHistory.Length);
    }
}

public class DashboardViewModelTests
{
    [Fact]
    public void Shows_real_static_information_on_first_visit()
    {
        var harness = new ShellHarness();
        var dashboard = harness.CreateDashboard();

        dashboard.OnNavigatedTo();

        Assert.Equal("TEST-PC", dashboard.MachineName);
        Assert.Equal("Windows 11 Pro", dashboard.OsTitle);
        Assert.Equal("Version 24H2 · Build 26100.2605 · X64", dashboard.OsDetail);
        Assert.Equal("Test CPU 9000", dashboard.ProcessorName);
        Assert.False(dashboard.HasCompatibilityWarning);
        Assert.Equal("Good morning", dashboard.Greeting);
        Assert.Single(dashboard.Drives);
        Assert.Equal(HealthLevel.Healthy, dashboard.StatusLevel);
        Assert.Equal("Test GPU 4090", dashboard.GraphicsSummary);
    }

    [Fact]
    public void Graphics_summary_prefers_real_adapters()
    {
        GraphicsAdapter Gpu(string name) => new(name, null, null, null, false, null);
        Assert.Equal("Real GPU", DashboardViewModel.DescribeGraphics([Gpu("Microsoft Basic Display Adapter"), Gpu("Real GPU")]));
        Assert.Equal("Microsoft Basic Display Adapter", DashboardViewModel.DescribeGraphics([Gpu("Microsoft Basic Display Adapter")]));
        Assert.Equal("No graphics adapter reported", DashboardViewModel.DescribeGraphics([]));
    }

    [Fact]
    public void Hardware_details_button_opens_the_monitor()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Navigation.NavigateTo(ModuleIds.Dashboard);
        var dashboard = Assert.IsType<DashboardViewModel>(harness.Shell.CurrentPage);

        dashboard.OpenHardwareDetailsCommand.Execute(null);

        Assert.Equal(ModuleIds.Monitoring, harness.Shell.SelectedModule?.Id);
    }

    [Fact]
    public void Cpu_reads_measuring_until_a_value_exists()
    {
        var harness = new ShellHarness();
        var dashboard = harness.CreateDashboard();
        dashboard.OnNavigatedTo();

        dashboard.ApplySample(new PerformanceSample(DateTimeOffset.Now, null, null, null, BatteryStatus.UnknownStatus));

        Assert.Equal("Measuring…", dashboard.CpuUsageText);
        Assert.Equal("Unavailable", dashboard.MemoryUsageText);
        Assert.Equal("Measuring…", dashboard.NetworkDownText);
        Assert.Equal("Unknown", dashboard.BatteryText);
    }

    [Fact]
    public void Windows_10_shows_a_compatibility_warning()
    {
        var harness = new ShellHarness();
        harness.SystemInfo.OperatingSystem = new OperatingSystemInfo("Windows 10 Pro", "Professional", "22H2", 19045, 0, "X64");
        var dashboard = harness.CreateDashboard();

        dashboard.OnNavigatedTo();

        Assert.True(dashboard.HasCompatibilityWarning);
        Assert.False(string.IsNullOrWhiteSpace(dashboard.CompatibilityMessage));
    }

    [Fact]
    public void Low_disk_space_changes_the_status()
    {
        var harness = new ShellHarness();
        harness.SystemInfo.Drives.Clear();
        harness.SystemInfo.Drives.Add(new DriveSnapshot(@"C:\", "", "NTFS", 1000, 20));
        var dashboard = harness.CreateDashboard();

        dashboard.OnNavigatedTo();

        Assert.Equal(HealthLevel.Attention, dashboard.StatusLevel);
        Assert.True(dashboard.Drives[0].IsLow);
    }

    [Fact]
    public void Failed_quick_action_is_reported_not_hidden()
    {
        var harness = new ShellHarness();
        harness.Launcher.NextResult = OperationResult.Failure("Access denied.");
        var dashboard = harness.CreateDashboard();

        dashboard.QuickActions.First(a => a.Title == "Device Manager").Command.Execute(null);

        Assert.Equal(new[] { SystemTool.DeviceManager }, harness.Launcher.Launched);
        var notification = Assert.Single(harness.Notifications.Posted);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Contains(harness.Activity.Entries, e => e.Severity == ActivitySeverity.Error);
    }

    [Fact]
    public void Successful_quick_action_is_recorded_as_activity()
    {
        var harness = new ShellHarness();
        var dashboard = harness.CreateDashboard();

        dashboard.QuickActions.First(a => a.Title == "Task Manager").Command.Execute(null);

        Assert.Empty(harness.Notifications.Posted);
        Assert.Single(harness.Activity.Entries);
    }

    [Theory]
    [InlineData(6, "Good morning")]
    [InlineData(13, "Good afternoon")]
    [InlineData(21, "Good evening")]
    [InlineData(2, "Good evening")]
    public void Greeting_follows_time_of_day(int hour, string expected)
        => Assert.Equal(expected, DashboardViewModel.BuildGreeting(hour));

    [Fact]
    public void Battery_descriptions_are_specific()
    {
        Assert.Equal(("No battery", "This PC runs on mains power."), DashboardViewModel.DescribeBattery(BatteryStatus.NoBattery));
        var charging = new BatteryStatus(BatteryPresence.Present, 80, true, true);
        Assert.Equal("Charging", DashboardViewModel.DescribeBattery(charging).Detail);
        var onBattery = new BatteryStatus(BatteryPresence.Present, null, false, false);
        Assert.Equal(("Charge unknown", "On battery"), DashboardViewModel.DescribeBattery(onBattery));
    }
}

public class SettingsViewModelTests
{
    private static (SettingsViewModel ViewModel, FakeSettingsService Settings, RecordingNotificationService Notifications) Create()
        => Create(new RecordingPreview());

    private static (SettingsViewModel ViewModel, FakeSettingsService Settings, RecordingNotificationService Notifications) Create(RecordingPreview preview)
    {
        var settings = new FakeSettingsService();
        var notifications = new RecordingNotificationService();
        var viewModel = new SettingsViewModel(
            settings,
            new FakeAppPaths(Path.GetTempPath()),
            new FakeShellLauncher(),
            notifications,
            new RecordingActivityLog(),
            NullLogger<SettingsViewModel>.Instance,
            new ElevatedStartViewModel(new avgstef.App.Demo.DemoStartupRegistration(), settings),
            preview);
        return (viewModel, settings, notifications);
    }

    private sealed class RecordingPreview : IAppearancePreview
    {
        public List<AppSettings> Previews { get; } = [];

        public void Preview(AppSettings settings) => Previews.Add(settings.Clone());
    }

    [Fact]
    public void Starts_clean_and_becomes_dirty_on_edit()
    {
        var (vm, _, _) = Create();
        Assert.False(vm.IsDirty);
        Assert.False(vm.SaveCommand.CanExecute(null));

        vm.LogRetentionDays = 60;

        Assert.True(vm.IsDirty);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Appearance_changes_preview_live_and_save_themselves()
    {
        var preview = new RecordingPreview();
        var (vm, settings, _) = Create(preview);
        preview.Previews.Clear();

        vm.Accent = AccentTheme.Magenta;
        vm.Surface = SurfaceStyle.Oled;

        Assert.False(vm.IsDirty);
        Assert.Equal(SurfaceStyle.Oled, preview.Previews[^1].Surface);
        Assert.Equal(AccentTheme.Magenta, preview.Previews[^1].Accent);

        await vm.FlushAppearanceAsync();

        Assert.Equal(AccentTheme.Magenta, settings.Current.Accent);
        Assert.Equal(SurfaceStyle.Oled, settings.Current.Surface);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public async Task Saving_the_look_does_not_save_other_unsaved_edits()
    {
        var (vm, settings, _) = Create();
        vm.LogRetentionDays = 90;
        vm.Glow = GlowLevel.Vivid;

        await vm.FlushAppearanceAsync();

        Assert.Equal(GlowLevel.Vivid, settings.Current.Glow);
        Assert.Equal(new AppSettings().LogRetentionDays, settings.Current.LogRetentionDays);
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public async Task Presets_apply_together_and_are_marked_selected()
    {
        var (vm, settings, _) = Create();
        var black = vm.Presets.Single(p => p.Name == "Black");

        black.SelectCommand.Execute(null);
        await vm.FlushAppearanceAsync();

        Assert.True(black.IsSelected);
        Assert.Equal("Black", vm.ActivePresetName);
        Assert.Equal(SurfaceStyle.Oled, settings.Current.Surface);
        Assert.Equal(GlowLevel.Normal, settings.Current.Glow);
        Assert.Equal(CornerStyle.Rounded, settings.Current.Corners);
        Assert.Single(vm.Presets, p => p.IsSelected);
    }

    [Fact]
    public void Custom_accent_is_applied_only_when_valid()
    {
        var (vm, _, _) = Create();

        vm.CustomAccentText = "#12";
        Assert.False(vm.IsCustomAccentTextValid);
        Assert.NotEqual(AccentTheme.Custom, vm.Accent);

        vm.CustomAccentText = "3a86ff";
        Assert.True(vm.IsCustomAccentTextValid);
        Assert.Equal(AccentTheme.Custom, vm.Accent);
        Assert.Equal("#3A86FF", vm.CustomAccentPreview);
    }

    [Fact]
    public void Display_name_is_cleaned_and_limited()
    {
        var (vm, _, _) = Create();
        vm.DisplayName = "Stef\u0007" + new string('x', 80);
        Assert.Equal(AppSettingsValidator.MaxDisplayNameLength, vm.DisplayName.Length);
        Assert.DoesNotContain('\u0007', vm.DisplayName);
    }

    [Fact]
    public void Hero_stats_describe_the_current_look()
    {
        var (vm, _, _) = Create();
        vm.InterfaceScale = 125;
        vm.AnimationSpeed = AnimationSpeed.Snappy;

        Assert.Equal("Graphite", vm.HeroStats[0].Value);
        Assert.Equal("125%", vm.HeroStats[2].Value);
        Assert.Equal("Snappy", vm.HeroStats[3].Value);
    }

    [Fact]
    public async Task Save_persists_and_clears_dirty_state()
    {
        var (vm, settings, notifications) = Create();
        vm.RefreshSeconds = 5;
        vm.EnableAnimations = false;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, settings.SaveCount);
        Assert.Equal(5, settings.Current.MonitoringRefreshSeconds);
        Assert.False(settings.Current.EnableAnimations);
        Assert.False(vm.IsDirty);
        Assert.Empty(notifications.Posted);
    }

    [Fact]
    public async Task A_change_saves_itself_and_can_be_undone()
    {
        var (vm, settings, _) = Create();
        vm.OnNavigatedTo();
        Assert.False(vm.CanUndo);

        // One after the other: the app runs both saves on the window's thread, a test on two threads at the same moment.
        vm.LogRetentionDays = 60;
        for (var i = 0; i < 100 && (settings.Current.LogRetentionDays != 60 || !vm.CanUndo); i++)
        {
            await Task.Delay(100);
        }

        vm.Glow = GlowLevel.Vivid;
        for (var i = 0; i < 100 && settings.Current.Glow != GlowLevel.Vivid; i++)
        {
            await Task.Delay(100);
        }

        Assert.Equal(60, settings.Current.LogRetentionDays);
        Assert.Equal(GlowLevel.Vivid, settings.Current.Glow);
        Assert.True(vm.CanUndo);

        await vm.UndoCommand.ExecuteAsync(null);

        Assert.Equal(new AppSettings().LogRetentionDays, settings.Current.LogRetentionDays);
        Assert.Equal(new AppSettings().Glow, settings.Current.Glow);
        Assert.False(vm.CanUndo);
    }

    [Fact]
    public async Task Failed_save_reports_the_real_error()
    {
        var (vm, settings, notifications) = Create();
        settings.SaveException = new IOException("Disk is full");
        vm.LogRetentionDays = 60;

        await vm.SaveCommand.ExecuteAsync(null);

        var error = Assert.Single(notifications.Posted);
        Assert.Equal(NotificationSeverity.Error, error.Severity);
        Assert.Equal("Disk is full", error.Message);
        Assert.True(vm.IsDirty);
    }

    [Fact]
    public void Revert_discards_edits()
    {
        var (vm, _, _) = Create();
        vm.LogRetentionDays = 90;

        vm.RevertCommand.Execute(null);

        Assert.Equal(new AppSettings().LogRetentionDays, vm.LogRetentionDays);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Restore_defaults_fills_the_form_without_saving()
    {
        var (vm, settings, _) = Create();
        settings.SetCurrent(new AppSettings { Accent = AccentTheme.Cyan, MinimumLogLevel = DiagnosticLevel.Error });
        vm.OnNavigatedTo();

        vm.RestoreDefaultsCommand.Execute(null);

        Assert.Equal(AccentTheme.Cyan, vm.Accent);
        Assert.Equal(DiagnosticLevel.Information, vm.MinimumLogLevel);
        Assert.True(vm.IsDirty);
        Assert.Equal(0, settings.SaveCount);
    }
}

public class NotificationCenterTests
{
    [Fact]
    public void Unread_count_resets_when_opened()
    {
        var notifications = new RecordingNotificationService();
        var center = new NotificationCenterViewModel(notifications, new ImmediateDispatcher());

        notifications.Post(NotificationSeverity.Info, "One", "a");
        notifications.Post(NotificationSeverity.Warning, "Two", "b");

        Assert.Equal(2, center.UnreadCount);
        Assert.Equal("Two", center.Items[0].Title);

        center.IsOpen = true;
        Assert.Equal(0, center.UnreadCount);
        Assert.False(center.HasUnread);
    }

    [Fact]
    public void Items_can_be_dismissed_and_cleared()
    {
        var notifications = new RecordingNotificationService();
        var center = new NotificationCenterViewModel(notifications, new ImmediateDispatcher());
        notifications.Post(NotificationSeverity.Info, "One", "a");
        notifications.Post(NotificationSeverity.Info, "Two", "b");

        center.Items[0].DismissCommand.Execute(null);
        Assert.Single(center.Items);

        center.ClearAllCommand.Execute(null);
        Assert.False(center.HasItems);
        Assert.False(center.ClearAllCommand.CanExecute(null));
    }

    [Fact]
    public void List_is_bounded()
    {
        var notifications = new RecordingNotificationService();
        var center = new NotificationCenterViewModel(notifications, new ImmediateDispatcher());
        for (var i = 0; i < NotificationCenterViewModel.MaxItems + 10; i++)
        {
            notifications.Post(NotificationSeverity.Info, $"N{i}", "x");
        }

        Assert.Equal(NotificationCenterViewModel.MaxItems, center.Items.Count);
        Assert.Equal("9+", center.UnreadBadge);
    }
}

public class ConverterTests
{
    private readonly EqualsToBooleanConverter _converter = new();

    [Fact]
    public void Matches_enum_and_number_parameters()
    {
        Assert.Equal(true, _converter.Convert(AccentTheme.Cyan, typeof(bool), "Cyan", CultureInfo.InvariantCulture));
        Assert.Equal(false, _converter.Convert(AccentTheme.Orange, typeof(bool), "Cyan", CultureInfo.InvariantCulture));
        Assert.Equal(true, _converter.Convert(5, typeof(bool), "5", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Converts_back_to_the_target_type_only_when_checked()
    {
        Assert.Equal(AccentTheme.Cyan, _converter.ConvertBack(true, typeof(AccentTheme), "Cyan", CultureInfo.InvariantCulture));
        Assert.Equal(10, _converter.ConvertBack(true, typeof(int), "10", CultureInfo.InvariantCulture));
        Assert.Same(Binding.DoNothing, _converter.ConvertBack(false, typeof(int), "10", CultureInfo.InvariantCulture));
    }
}
