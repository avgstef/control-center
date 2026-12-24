using avgstef.App.Services;
using avgstef.App.ViewModels;
using avgstef.Core.Modules;
using avgstef.Core.Optimization;
using avgstef.Modules;
using avgstef.Modules.Optimization;

namespace avgstef.UnitTests.App;

/// <summary>The seven areas, their tabs and the search over everything.</summary>
public class AreaTests
{
    [Fact]
    public void Every_tab_leads_to_a_page_that_exists_and_no_tab_is_there_twice()
    {
        var catalog = new ModuleCatalog();
        var tabs = ModuleSections.Areas.SelectMany(a => a.Tabs).ToList();

        Assert.Equal(7, ModuleSections.Areas.Count);
        Assert.All(tabs, t => Assert.NotNull(catalog.Find(t.ModuleId)));
        Assert.Equal(tabs.Count, tabs.Select(t => t.Target).Distinct().Count());
        foreach (var area in ModuleSections.Areas)
        {
            Assert.Equal(area.Tabs.Count, area.Tabs.Select(t => t.Title).Distinct().Count());
            Assert.Equal(area.Id, area.Tabs[0].ModuleId);
        }
    }

    [Fact]
    public void Every_part_of_the_game_tools_has_a_tab()
    {
        var parts = ModuleSections.Areas.SelectMany(a => a.Tabs).Where(t => t.ModuleId == ModuleIds.Gaming).Select(t => t.Section).ToList();

        // The library is the first tab of Games, and the ping test is part of the Network page.
        Assert.Equal(Enum.GetNames<GamingTab>().Where(n => n is not (nameof(GamingTab.Library) or nameof(GamingTab.Network))).Order(), parts.Order());
    }

    [Fact]
    public void The_old_places_open_in_their_new_area()
    {
        foreach (var (old, area, tab) in new[]
        {
            (ModuleIds.Debloat, "Tune", "Preinstalled apps"), (ModuleIds.Updates, "Care", "Apps"), (ModuleIds.Startup, "Care", "Clean up"), (ModuleIds.Monitoring, "Performance", "Live readings"),
            (ModuleIds.Widgets, "Overlay", "Widgets"), (ModuleIds.Network, "Measure", "Network"), (ModuleIds.Recovery, "Care", "Backups"),
        })
        {
            var harness = new ShellHarness();
            harness.Shell.Initialize();

            Assert.True(harness.Navigation.NavigateTo(old));

            Assert.Equal(area, harness.Shell.CurrentTitle);
            Assert.Equal(tab, Assert.Single(harness.Shell.Tabs, t => t.IsActive).Title);
        }
    }

    [Fact]
    public void A_tab_opens_its_page_and_becomes_the_active_one()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        harness.Navigation.NavigateTo(ModuleIds.Tune);
        Assert.True(harness.Shell.HasTabs);

        harness.Shell.Tabs.Single(t => t.Title == "Windows look").OpenCommand.Execute(null);

        Assert.Equal(ModuleIds.Personalization, harness.Navigation.CurrentModule?.Id);
        Assert.Equal("Windows look", Assert.Single(harness.Shell.Tabs, t => t.IsActive).Title);
        Assert.Equal("Tune", harness.Shell.CurrentTitle);
    }

    [Fact]
    public void A_page_comes_from_the_side_of_the_place_that_was_clicked()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        (int, int) Way() => (harness.Shell.PageSide, harness.Shell.PageHeightSide);

        harness.Navigation.NavigateTo(ModuleIds.Tune);
        Assert.Equal((0, 1), Way());
        harness.Navigation.NavigateTo(ModuleIds.Personalization);
        Assert.Equal((1, 0), Way());
        harness.Navigation.NavigateTo(ModuleIds.Debloat);
        Assert.Equal((-1, 0), Way());
        harness.Navigation.NavigateTo(ModuleIds.Games);
        Assert.Equal((0, -1), Way());

        // The same place again does not move.
        var stamp = harness.Shell.PageStamp;
        harness.Navigation.NavigateTo(ModuleIds.Games);
        Assert.Equal(stamp, harness.Shell.PageStamp);

        harness.Navigation.NavigateTo(ModuleIds.Settings);
        Assert.Equal((0, 1), Way());
        harness.Navigation.NavigateTo(ModuleIds.Home);
        Assert.Equal((0, -1), Way());
    }

    [Fact]
    public void Home_has_no_tabs()
    {
        var harness = new ShellHarness();
        harness.Shell.Initialize();
        Assert.False(harness.Shell.HasTabs);
        Assert.Equal(0, harness.Shell.RailIndex);
    }

    [Fact]
    public void A_page_that_changes_its_part_moves_the_tab_and_the_area()
    {
        var page = new PartPage();
        var navigation = new NavigationService(new ModuleCatalog(), new OnePage(page), Microsoft.Extensions.Logging.Abstractions.NullLogger<NavigationService>.Instance);
        var harness = new ShellHarness();
        var shell = new ShellViewModel(harness.Catalog, navigation, harness.SystemInfo, harness.Monitor, harness.NotificationCenter, harness.Dispatcher, new ConfirmationService());

        navigation.NavigateTo(ModuleSections.Display);
        Assert.Equal("Display", page.CurrentSection);
        Assert.Equal("Measure", shell.CurrentTitle);

        page.ShowSection("Sessions");
        Assert.Equal("Sessions", Assert.Single(shell.Tabs, t => t.IsActive).Title);
        Assert.Equal(1, shell.RailIndex);
    }

    [Theory]
    [InlineData("mouse accel", FoundKind.Tweak)]
    [InlineData("crosshair", FoundKind.Page)]
    [InlineData("accent", FoundKind.Setting)]
    [InlineData("large files", FoundKind.Page)]
    [InlineData("hz", FoundKind.Page)]
    public void Search_finds_pages_tweaks_and_settings(string query, FoundKind kind)
    {
        var found = new FindAnything(new ModuleCatalog(), new ShellHarness().Navigation).Search(query);
        Assert.Contains(found, f => f.Kind == kind);
        Assert.InRange(found.Count, 1, 12);
    }

    [Theory]
    [InlineData("overclock", ModuleSections.Graphics)]
    [InlineData("polling rate", ModuleSections.Controller)]
    [InlineData("shader cache", ModuleSections.GameCaches)]
    [InlineData("bloatware", ModuleIds.Debloat)]
    [InlineData("optimization", ModuleIds.Optimization)]
    [InlineData("winget", ModuleIds.Software)]
    [InlineData("restore point", ModuleIds.Recovery)]
    public void The_words_people_use_find_the_right_page(string query, string target)
        => Assert.Contains(new FindAnything(new ModuleCatalog(), new ShellHarness().Navigation).Search(query), f => f.Kind == FoundKind.Page && f.Id == target);

    [Fact]
    public void A_found_tweak_is_only_shown_never_applied()
    {
        var harness = new ShellHarness();
        var find = new FindAnything(harness.Catalog, harness.Navigation);
        TweakDefinition? chosen = null;
        find.TweakChosen += (_, tweak) => chosen = tweak;
        var some = TweakCatalog.Offered.First();

        find.Search(some.Name).First(f => f.Kind == FoundKind.Tweak).Open();

        Assert.Equal(some, chosen);
        Assert.Equal(ModuleIds.Optimization, harness.Navigation.CurrentModule?.Id);
    }

    [Fact]
    public void Games_and_actions_of_the_running_app_are_found_and_run()
    {
        var ran = 0;
        var harness = new ShellHarness();
        var find = new FindAnything(harness.Catalog, harness.Navigation, () => [new FoundItem(FoundKind.Action, "boost", "Turn Game Boost on", "Closes chosen apps", "Icon.Rocket", () => ran++)]);

        var item = find.Search("boost on").First();
        Assert.Equal(0, ran);
        item.Open();

        Assert.Equal(FoundKind.Action, item.Kind);
        Assert.Equal(1, ran);
    }

    [Fact]
    public void Retired_tweaks_are_not_offered_by_the_search()
    {
        var retired = TweakCatalog.All.Where(t => t.IsRetired).ToList();
        Assert.NotEmpty(retired);
        var find = new FindAnything(new ModuleCatalog(), new ShellHarness().Navigation);
        Assert.All(retired, t => Assert.DoesNotContain(find.Search(t.Name), f => f.Id == t.Id));
    }

    [Theory]
    [InlineData(0, "0 apps")]
    [InlineData(1, "1 app")]
    [InlineData(2, "2 apps")]
    public void Amounts_read_like_a_sentence(long number, string expected)
        => Assert.Equal(expected, avgstef.Core.Formatting.Amount.Of(number, "app"));

    private sealed class PartPage : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IPageWithSections
    {
        public string? CurrentSection { get; private set; } = "Boost";

        public void ShowSection(string sectionId)
        {
            CurrentSection = sectionId;
            OnPropertyChanged("SelectedTab");
        }
    }

    private sealed class OnePage(object page) : IPageViewModelFactory
    {
        public object Create(ModuleDescriptor module) => page;
    }
}
