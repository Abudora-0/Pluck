using Pluck.Core.Search;

namespace Pluck.Core.Tests;

public class FuzzyMatcherTests
{
    [Fact]
    public void Substring_match_reports_its_positions()
    {
        var positions = new List<int>();
        Assert.True(FuzzyMatcher.Score("Q3_Invoices_scan.pdf", "invo", positions) > 0);
        Assert.Equal([3, 4, 5, 6], positions);
    }

    [Fact]
    public void Prefix_beats_middle_and_substring_beats_scattered()
    {
        var prefix = FuzzyMatcher.Score("invoice.pdf", "inv");
        var middle = FuzzyMatcher.Score("old_reinvest.pdf", "inv");
        var scattered = FuzzyMatcher.Score("i_n_v.pdf", "inv");
        Assert.True(prefix > middle);
        Assert.True(middle > scattered);
        Assert.True(scattered > 0);
    }

    [Fact]
    public void Word_initials_match()
    {
        var positions = new List<int>();
        Assert.True(FuzzyMatcher.Score("Report_final.pdf", "rf", positions) > 0);
        Assert.Equal([0, 7], positions);
    }

    [Theory]
    [InlineData("Über_Report.TXT", "über", new[] { 0, 1, 2, 3 })]
    [InlineData("Über_Report.TXT", "ürt", new[] { 0, 5, 12 })]
    [InlineData("2026 Budget.xlsx", "2bx", new[] { 0, 5, 12 })]
    public void Case_and_letters_outside_ascii_match(string text, string token, int[] expected)
    {
        var positions = new List<int>();
        Assert.True(FuzzyMatcher.Score(text, token, positions) > 0);
        Assert.Equal(expected, positions);
    }

    [Theory]
    [InlineData("invoice.pdf", "xq")]
    [InlineData("abc", "abcd")]
    [InlineData("something_totally_unrelated_but_long", "sg")]
    public void Misses_and_scattered_noise_score_zero(string text, string token)
    {
        var positions = new List<int>();
        Assert.Equal(0, FuzzyMatcher.Score(text, token, positions));
        Assert.Empty(positions);
    }
}
