using PalServerLauncher.Views;

namespace PalServerLauncher.Tests.Ui;

public class TextFinderTests
{
    private const string Text = "Melpaca alpaca ALPACA";

    [Fact]
    public void Forward_finds_next_match_from_caret()
    {
        Assert.Equal(8, TextFinder.Find(Text, "alpaca", 1, forward: true, matchCase: false));
        Assert.Equal(15, TextFinder.Find(Text, "alpaca", 9, forward: true, matchCase: false));
    }

    [Fact]
    public void Forward_wraps_to_start()
    {
        Assert.Equal(8, TextFinder.Find(Text, "alpaca", 16, forward: true, matchCase: false));
    }

    [Fact]
    public void Backward_finds_previous_and_wraps_to_end()
    {
        Assert.Equal(8, TextFinder.Find(Text, "alpaca", 15, forward: false, matchCase: false));
        Assert.Equal(15, TextFinder.Find(Text, "alpaca", 8, forward: false, matchCase: false));
    }

    [Fact]
    public void Match_case_skips_differently_cased_matches()
    {
        Assert.Equal(15, TextFinder.Find(Text, "ALPACA", 0, forward: true, matchCase: true));
        Assert.Equal(-1, TextFinder.Find(Text, "Alpaca", 0, forward: true, matchCase: true));
    }

    [Fact]
    public void Empty_query_or_text_has_no_match()
    {
        Assert.Equal(-1, TextFinder.Find(Text, "", 0, forward: true, matchCase: false));
        Assert.Equal(-1, TextFinder.Find("", "a", 0, forward: true, matchCase: false));
        Assert.Equal((0, 0), TextFinder.Count(Text, "", 0, matchCase: false));
    }

    [Fact]
    public void Count_reports_position_and_total()
    {
        Assert.Equal((1, 2), TextFinder.Count(Text, "alpaca", 8, matchCase: false));
        Assert.Equal((1, 1), TextFinder.Count(Text, "ALPACA", 15, matchCase: true));
    }
}
