using GMHub.Core.Domain;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Working out what season it is from the league's own sheet names.
///
/// This replaced a constant in the code. The constant was wrong for however long it took someone
/// to notice and ship a new build, and everything keyed by season — caps, picks, futures,
/// fixtures — was wrong with it. The titles below are the real ones.
/// </summary>
public class SeasonNumberTests
{
    [Theory]
    [InlineData("S27 RSC 3s Contracts", 27)]
    [InlineData("S27 3s Schedules", 27)]
    [InlineData("S27 Draft Layout", 27)]
    [InlineData("S27 GM RSC Numbers ", 27)]
    [InlineData("Season 28 Future Draft Picks", 28)]
    [InlineData("RSC S26 RPV", 26)]
    [InlineData("RSCC S22 RPV", 22)]
    public void ARealSheetTitle_YieldsItsSeason(string title, int expected)
        => Assert.Equal(expected, SeasonNumber.FromTitle(title));

    [Theory]
    [InlineData("2.0 Tyrants of the Sea Draft Planner")]   // a number, but not a season
    [InlineData("Franchise Hub Copy V5")]
    [InlineData("")]
    [InlineData(null)]
    public void ATitleWithNoSeasonInIt_YieldsNothing(string? title)
        => Assert.Null(SeasonNumber.FromTitle(title));

    /// <summary>
    /// The one that would do real damage: a title with digits that are not a season must not be
    /// read as one, because the answer silently becomes the key every table is written under.
    /// </summary>
    [Fact]
    public void StrayDigits_AreNotReadAsASeason()
    {
        Assert.Null(SeasonNumber.FromTitle("Tyrants 3s Roster"));
        Assert.Null(SeasonNumber.FromTitle("Copy of 2024 archive"));
    }

    [Fact]
    public void TheMatchIsWholeWord_SoAWordEndingInSIsNotASeason()
    {
        Assert.Null(SeasonNumber.FromTitle("Playoffs2 bracket"));
        Assert.Equal(5, SeasonNumber.FromTitle("Tyrants S5 archive"));
    }

    [Fact]
    public void SeasonIsWrittenBackInTheFormTheDatabaseUses()
    {
        Assert.Equal("S27", SeasonNumber.Format(27));
        Assert.Equal(27, SeasonNumber.Parse("S27"));
        Assert.Equal(27, SeasonNumber.Parse("s27"));
        Assert.Equal(27, SeasonNumber.Parse(" S27 "));
        Assert.Null(SeasonNumber.Parse("not a season"));
    }

    /// <summary>
    /// Futures are traded for the season AFTER the current one, which is why the futures sheet is
    /// a season ahead of every other sheet and why that is not a mistake to correct.
    /// </summary>
    [Fact]
    public void TheNextSeason_IsOneOnFromTheCurrentOne()
    {
        Assert.Equal("S28", SeasonNumber.Next("S27"));
        Assert.Equal("S100", SeasonNumber.Next("S99"));
    }

    [Fact]
    public void RollingOverToTheNextSeason_WorksFromASheetTitleAlone()
    {
        var current = SeasonNumber.Format(SeasonNumber.FromTitle("S27 RSC 3s Contracts")!.Value);
        Assert.Equal("S27", current);

        // And the futures sheet independently agrees on what next season is.
        Assert.Equal(
            SeasonNumber.Parse(SeasonNumber.Next(current)),
            SeasonNumber.FromTitle("Season 28 Future Draft Picks"));
    }

    [Fact]
    public void AnUnparseableSeason_IsLeftAloneRatherThanGuessed()
        => Assert.Equal("garbage", SeasonNumber.Next("garbage"));
}
