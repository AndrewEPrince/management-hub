using GMHub.Core.Domain;
using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Every pick string here is copied verbatim out of the league's S28 futures sheet. The
/// column is hand-typed, so the variation is the specification — not something to tidy up.
/// </summary>
public class FuturesLogMapperTests
{
    [Theory]
    // The common form.
    [InlineData("Heimfari's S28 3rd Round Challenger", "Heimfari", 3, Tier.Challenger)]
    [InlineData("ShoddyWolfman's S28 5th Round Challenger", "ShoddyWolfman", 5, Tier.Challenger)]
    // Lowercase tier and round.
    [InlineData("Dyl's S28 3rd round elite", "Dyl", 3, Tier.Elite)]
    // "Season 28" spelled out.
    [InlineData("Hawkish's Season 28 4th round Veteran", "Hawkish", 4, Tier.Veteran)]
    // Round written after the word.
    [InlineData("pythagorjags’ S28 Round 4 Challenger", "pythagorjags", 4, Tier.Challenger)]
    // No possessive at all.
    [InlineData("Gama The Dwarf S28 3rd Round Premier", "Gama The Dwarf", 3, Tier.Premier)]
    // Curly opening quote used as an apostrophe.
    [InlineData("bradyK-‘s S28 4th round Veteran", "bradyK-", 4, Tier.Veteran)]
    // Right single quote.
    [InlineData("xEaglex20x’s S28 5th round Elite", "xEaglex20x", 5, Tier.Elite)]
    // An extra word, and a lowercase season.
    [InlineData("Zoomin's s28 future 5th round Rival", "Zoomin", 5, Tier.Rival)]
    // A name containing spaces, and the tier name appearing inside it would be a trap.
    [InlineData("x Arc Fives x's S28 4th round Challenger", "x Arc Fives x", 4, Tier.Challenger)]
    [InlineData("x ARC Fives x's S28 5th round Challenger", "x ARC Fives x", 5, Tier.Challenger)]
    public void ReadsEveryFormTheLeagueActuallyTypes(
        string text, string expectedGm, int expectedRound, Tier expectedTier)
    {
        Assert.True(FuturesLogMapper.TryParsePick(
            text, out var tier, out var round, out var gm, out var season, out var problem), problem);

        Assert.Equal(expectedTier, tier);
        Assert.Equal(expectedRound, round);
        Assert.Equal(expectedGm, gm);
        Assert.Equal(28, season);
    }

    [Theory]
    [InlineData("Heimfari's S28 3rd Round", "no tier name in it")]
    [InlineData("Heimfari's S28 Challenger", "no round in it")]
    [InlineData("S28 3rd Round Challenger", "no owner name before the pick")]
    public void SaysWhyRatherThanFailingSilently(string text, string expectedProblem)
    {
        Assert.False(FuturesLogMapper.TryParsePick(
            text, out _, out _, out _, out _, out var problem));
        Assert.Equal(expectedProblem, problem);
    }

    [Fact]
    public void ATierNameInsideAPlayerOrGmNameIsNotMistakenForTheTier()
    {
        // "Master" here is part of a team name, not the tier — the word-boundary check is
        // what stops it being read as one.
        Assert.True(FuturesLogMapper.TryParsePick(
            "Mastermind's S28 2nd Round Rival", out var tier, out var round, out var gm, out _, out _));
        Assert.Equal(Tier.Rival, tier);
        Assert.Equal(2, round);
        Assert.Equal("Mastermind", gm);
    }

    // ---- the log itself ----

    private static readonly string[] Header =
    [
        "Verified", "Date", "GM (A)", "Pick Received (Given by GM B)",
        "Pick Lost (Or Pick GM A giving to GM B)", "GM (B)", "Transaction Manager", "Notes"
    ];

    [Fact]
    public void AReceivedPickGoesToGmA_AndALostPickGoesToGmB()
    {
        var grid = new[]
        {
            Header,
            ["TRUE", "8/17", "pythagorjags", "Heimfari's S28 3rd Round Challenger", "", "Heimfari", "", ""],
            ["TRUE", "8/18", "SavedHawk", "", "SavedHawk's S28 4th Round Veteran", "ShoddyWolfman", "", ""]
        };

        var (transfers, warnings) = FuturesLogMapper.Parse(grid, expectedSeason: 28);

        Assert.Empty(warnings);
        Assert.Equal(2, transfers.Count);

        // A received it, so A ends up holding it.
        Assert.Equal("Heimfari", transfers[0].OriginGm);
        Assert.Equal("pythagorjags", transfers[0].ReceivingGm);

        // A lost it, so B ends up holding it.
        Assert.Equal("SavedHawk", transfers[1].OriginGm);
        Assert.Equal("ShoddyWolfman", transfers[1].ReceivingGm);
    }

    [Fact]
    public void OneCellCanCarrySeveralPicks()
    {
        // A real row: two picks went the same way in a single trade.
        var grid = new[]
        {
            Header,
            ["TRUE", "8/20", "ArcFives", "",
             "x Arc Fives x's S28 4th round Challenger\nx Arc Fives x's S28 4th round Elite",
             "SavedHawk", "", ""]
        };

        var (transfers, warnings) = FuturesLogMapper.Parse(grid, expectedSeason: 28);

        Assert.Empty(warnings);
        Assert.Equal(2, transfers.Count);
        Assert.All(transfers, t => Assert.Equal("SavedHawk", t.ReceivingGm));
        Assert.Equal([Tier.Challenger, Tier.Elite], transfers.Select(t => t.Tier));
    }

    [Fact]
    public void UnverifiedRowsAreReadButFlagged_NotDiscardedQuietly()
    {
        var grid = new[]
        {
            Header,
            ["FALSE", "8/21", "squashy", "", "Zoomin's s28 future 5th round Rival", "Zoomin", "", ""]
        };

        var transfer = Assert.Single(FuturesLogMapper.Parse(grid, expectedSeason: 28).Transfers);
        Assert.False(transfer.Verified);
        // The row number is kept so a warning can point at the actual sheet row.
        Assert.Equal(2, transfer.SheetRow);
    }

    [Fact]
    public void APickForADifferentSeasonIsRefused()
    {
        var grid = new[]
        {
            Header,
            ["TRUE", "8/20", "dyl", "Heimfari's S29 3rd Round Challenger", "", "Heimfari", "", ""]
        };

        var (transfers, warnings) = FuturesLogMapper.Parse(grid, expectedSeason: 28);

        Assert.Empty(transfers);
        Assert.Contains("is for S29", Assert.Single(warnings));
    }

    [Fact]
    public void AMissingHeaderIsReportedRatherThanReadAsZeroTrades()
    {
        // Silently returning nothing would look exactly like a season with no trades yet.
        var grid = new[] { new[] { "Something", "Else", "Entirely" }, new[] { "a", "b", "c" } };

        var (transfers, warnings) = FuturesLogMapper.Parse(grid, expectedSeason: 28);

        Assert.Empty(transfers);
        Assert.Contains("could not find", Assert.Single(warnings));
    }

    // ---- GM name matching ----

    private static readonly string[] KnownGms =
    [
        "x ARC Fives x", "MeOnDisplay", "ShoddyWolfman", "PoupSoup", "Wheelchair {LFLegs}",
        "Irishhhh", "bradyK-", "Squashy", "dyl", "Gama The Dwarf", "SavedHawk", "pythagorjags",
        "Heimfari", "Hawkish", "Zoomin", "AlteredSp4rky", "CarnageWolfBite", "FerrisCrueller",
        "RobFromCSA", "xEaglex20x", "Tinsel", "Saucy Rexy"
    ];

    [Theory]
    [InlineData("ArcFives", "x ARC Fives x")]
    [InlineData("x Arc Fives x", "x ARC Fives x")]
    [InlineData("meondisplay", "MeOnDisplay")]
    [InlineData("shoddyWolfman", "ShoddyWolfman")]
    [InlineData("Shoddywolfman", "ShoddyWolfman")]
    [InlineData("Poop Soup", "PoupSoup")]     // one letter out
    [InlineData("WheelChair", "Wheelchair {LFLegs}")]
    [InlineData("Irish", "Irishhhh")]
    [InlineData("BradyK-", "bradyK-")]
    [InlineData("squashy", "Squashy")]
    [InlineData("Dyl", "dyl")]
    public void MatchesTheNamesGmsActuallyType(string typed, string expected)
        => Assert.Equal(expected, FuturesLogMapper.ResolveGm(typed, KnownGms));

    [Fact]
    public void AnUnknownNameIsUnresolvedRatherThanMatchedToSomethingClose()
    {
        Assert.Null(FuturesLogMapper.ResolveGm("SomeoneEntirelyNew", KnownGms));
        Assert.Null(FuturesLogMapper.ResolveGm("", KnownGms));
    }

    [Fact]
    public void AnAmbiguousNameIsRefused_RatherThanPickingOne()
    {
        // Attributing a pick to the wrong GM is worse than reporting that it couldn't be read.
        string[] confusable = ["Sparky", "Sparkz"];
        Assert.Null(FuturesLogMapper.ResolveGm("Spark", confusable));
    }
}
