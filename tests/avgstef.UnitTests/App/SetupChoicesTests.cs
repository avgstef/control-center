using avgstef.App.Services;
using avgstef.Core.Configuration;

namespace avgstef.UnitTests.App;

public class SetupChoicesTests
{
    [Fact]
    public void Without_answers_from_the_setup_nothing_changes()
    {
        var settings = new AppSettings();

        Assert.False(SetupChoices.Apply(settings, _ => null));
        Assert.False(SetupChoices.Apply(settings, _ => true));

        Assert.True(settings.ShowGameFootage && settings.DownloadAppIcons && settings.CheckForNewVersion);
        Assert.Equal(new AppSettings().UpdateCheckIntervalHours, settings.UpdateCheckIntervalHours);
    }

    [Theory]
    [InlineData("OnlinePictures", false, true, true)]
    [InlineData("CheckNewVersion", true, false, true)]
    [InlineData("CheckAppUpdates", true, true, false)]
    public void Each_no_turns_off_exactly_its_own_connection(string refused, bool pictures, bool version, bool updates)
    {
        var settings = new AppSettings();

        Assert.True(SetupChoices.Apply(settings, name => name != refused));

        Assert.Equal(pictures, settings.ShowGameFootage);
        Assert.Equal(pictures, settings.DownloadAppIcons);
        Assert.Equal(version, settings.CheckForNewVersion);
        Assert.Equal(updates, settings.UpdateCheckIntervalHours > 0);
    }
}
