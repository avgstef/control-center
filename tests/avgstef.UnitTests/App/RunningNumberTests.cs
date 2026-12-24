using avgstef.App.ViewModels;
using avgstef.Resources.Controls;
using System.Collections.ObjectModel;

namespace avgstef.UnitTests.App;

/// <summary>Numbers that run to their value, and lists that keep what did not change.</summary>
public class RunningNumberTests
{
    [Theory]
    [InlineData("51", 51, "26")]
    [InlineData("78 °C", 78, "39 °C")]
    [InlineData("12.4 GB", 12.4, "6.2 GB")]
    [InlineData("12,4 GB", 12.4, "6,2 GB")]
    [InlineData("1.4 per min", 1.4, "0.7 per min")]
    [InlineData("1,917 MHz", 1917, "959 MHz")]
    [InlineData("10,000.5", 10000.5, "5,000.3")]
    [InlineData("1\u00A0200 MB/s", 1200, "600 MB/s")]
    public void A_text_with_one_number_can_be_written_with_another_one(string text, double value, string half)
    {
        var number = RunningNumber.Read(text);

        Assert.NotNull(number);
        Assert.Equal(value, number.Value, 6);
        Assert.Equal(text, number.At(number.Value));
        Assert.Equal(half, number.At(number.Value / 2 + 0.000001));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Off")]
    [InlineData("1 h 42 min")]
    [InlineData("about 1 in 5 min")]
    [InlineData("v2.3.0")]
    [InlineData("0.125")]
    public void Every_other_text_simply_stands_there(string? text) => Assert.Null(RunningNumber.Read(text));

    [Fact]
    public void A_number_only_runs_into_one_that_says_the_same_thing()
    {
        Assert.True(RunningNumber.Read("9.4 MB/s")!.IsLike(RunningNumber.Read("12 MB/s")));
        Assert.False(RunningNumber.Read("900 KB/s")!.IsLike(RunningNumber.Read("1.1 MB/s")));
        Assert.False(RunningNumber.Read("5 °C")!.IsLike(null));
    }

    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("abc", "bc")]
    [InlineData("abc", "xabc")]
    [InlineData("abc", "cab")]
    [InlineData("abcd", "dxb")]
    [InlineData("", "ab")]
    [InlineData("ab", "")]
    public void A_list_ends_up_as_wanted(string before, string after)
    {
        var shown = new ObservableCollection<string>(before.Select(c => c.ToString()));

        ListUpdate.Apply(shown, after.Select(c => c.ToString()).ToList(), c => c, (a, b) => a == b);

        Assert.Equal(after, string.Concat(shown));
    }

    [Fact]
    public void Only_what_is_different_changes_in_a_list()
    {
        var shown = new ObservableCollection<(int Id, string Text)>([(1, "a"), (2, "b"), (3, "c")]);
        var changes = 0;
        shown.CollectionChanged += (_, _) => changes++;

        ListUpdate.Apply<(int Id, string Text)>(shown, [(1, "a"), (3, "new")], i => i.Id, (a, b) => a == b);

        Assert.Equal([(1, "a"), (3, "new")], shown);
        Assert.Equal(2, changes);
    }
}
