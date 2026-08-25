using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Reading the league's schedule sheet.
///
/// The layout is an opponent grid — a header row of team names, then one row per match day where
/// each cell is that column-team's opponent. The traps are all cells that LOOK like opponents but
/// are not: division headings, playoff stage descriptions, and the row labels the sheet mirrors at
/// both ends of every row. Each test below is one of those, taken from the real S27 sheet.
/// </summary>
public class SeasonScheduleMapperTests
{
    private static IReadOnlyList<IReadOnlyList<string>> Grid(params string[][] rows)
        => rows.Select(r => (IReadOnlyList<string>)r.ToList()).ToList();

    /// <summary>A single-conference tier, shaped like the real Legend and Amateur tabs.</summary>
    private static IReadOnlyList<IReadOnlyList<string>> SimpleTier() => Grid(
        [""],
        ["", "", "Legend Schedule"],
        ["", "Playoffs", "Aces", "Bumps", "Orochi", "Legati", "Playoffs"],
        ["", "Preseason 1", "Bumps", "Aces", "Legati", "Orochi", "8/26/2026"],
        ["", "Match Day 1", "Orochi", "Legati", "Aces", "Bumps", "9/9/2026"],
        ["", "Match Day 2", "Legati", "Orochi", "Bumps", "Aces", "9/14/2026"]);

    [Fact]
    public void EachRow_BecomesOneFixturePerTeam()
    {
        var (fixtures, _) = SeasonScheduleMapper.Parse("Legend", SimpleTier());

        // 3 match days x 4 teams
        Assert.Equal(12, fixtures.Count);
        Assert.Equal(4, fixtures.Select(f => f.Team).Distinct().Count());
    }

    /// <summary>
    /// The grid states each match twice, once from each side. Both are kept so "what does this
    /// team play" is a single lookup rather than a search of two columns.
    /// </summary>
    [Fact]
    public void EveryFixture_IsStoredFromBothSides()
    {
        var (fixtures, _) = SeasonScheduleMapper.Parse("Legend", SimpleTier());

        foreach (var f in fixtures)
            Assert.Contains(fixtures, other =>
                other.MatchDay == f.MatchDay && other.Team == f.Opponent && other.Opponent == f.Team);
    }

    [Fact]
    public void TheDateAtTheEndOfARow_IsReadOntoEveryFixtureInIt()
    {
        var (fixtures, _) = SeasonScheduleMapper.Parse("Legend", SimpleTier());

        Assert.All(fixtures.Where(f => f.MatchDay == "Match Day 1"),
            f => Assert.Equal(new DateOnly(2026, 9, 9), f.PlayedOn));
    }

    [Fact]
    public void PreseasonDays_AreMarkedAndSortBeforeTheRegularSeason()
    {
        var (fixtures, _) = SeasonScheduleMapper.Parse("Legend", SimpleTier());

        var pre = fixtures.First(f => f.MatchDay == "Preseason 1");
        var day1 = fixtures.First(f => f.MatchDay == "Match Day 1");

        Assert.True(pre.IsPreseason);
        Assert.False(day1.IsPreseason);
        Assert.True(pre.MatchDayNum < day1.MatchDayNum);
    }

    [Fact]
    public void TheTabName_BecomesTheTier_AndIsRankedWhenRecognised()
    {
        var (fixtures, _) = SeasonScheduleMapper.Parse("Legend", SimpleTier());

        Assert.All(fixtures, f => Assert.Equal("Legend", f.Tier));
        Assert.All(fixtures, f => Assert.Equal(0, f.TierNum));   // Legend is the top tier
    }

    // ---- cells that are not opponents ----

    /// <summary>
    /// Division headings sit in the team columns of a label row. Read positionally they become
    /// fixtures against a division — which is what the first version of this mapper did.
    /// </summary>
    [Fact]
    public void DivisionHeadings_AreNotTreatedAsOpponents()
    {
        var grid = Grid(
            ["", "Playoffs", "Aces", "Bumps", "Orochi", "Legati", "Playoffs"],
            ["", "In Conference", "Cloud Division", "", "Ember Division", "", "In Conference"],
            ["", "Match Day 1", "Bumps", "Aces", "Legati", "Orochi", "9/9/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Master", grid);

        Assert.Equal(4, fixtures.Count);
        Assert.DoesNotContain(fixtures, f => f.Opponent.Contains("Division"));
    }

    /// <summary>
    /// A playoff row names its stage where opponents would go. Every team would otherwise be
    /// scheduled against that sentence.
    /// </summary>
    [Fact]
    public void PlayoffStageRows_ProduceNoFixtures()
    {
        var grid = Grid(
            ["", "Playoffs", "Aces", "Bumps", "Orochi", "Legati", "Playoffs"],
            ["", "Match Day 1", "Bumps", "Aces", "Legati", "Orochi", "9/9/2026"],
            ["", "Match Day 15", "Wild-Card (9:45 PM ET) / Quarterfinals (10:30 PM ET)", "", "", "", "11/4/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Elite", grid);

        Assert.Equal(4, fixtures.Count);
        Assert.DoesNotContain(fixtures, f => f.Opponent.Contains("Wild-Card"));
    }

    /// <summary>
    /// A team that is not named in any header on the tab is not a team. This is what rejects
    /// every stray cell without a list of special cases to keep up to date.
    /// </summary>
    [Fact]
    public void AnOpponentTheSheetNeverNamesAsATeam_IsRejected()
    {
        var grid = Grid(
            ["", "Playoffs", "Aces", "Bumps", "Playoffs"],
            ["", "Match Day 1", "Bumps", "Someone Else Entirely", "9/9/2026"]);

        var (fixtures, warnings) = SeasonScheduleMapper.Parse("Legend", grid);

        Assert.DoesNotContain(fixtures, f => f.Opponent == "Someone Else Entirely");
        Assert.Contains(warnings, w => w.Contains("not a known team"));

        // Rejecting the cell left Bumps with no opponent, so the pairing is completed from the
        // Aces side — the same repair as a blank cell, because that is what it now is.
        Assert.Equal(2, fixtures.Count);
        Assert.Contains(fixtures, f => f.Team == "Aces" && f.Opponent == "Bumps");
        Assert.Contains(fixtures, f => f.Team == "Bumps" && f.Opponent == "Aces");
    }

    // ---- conferences ----

    [Fact]
    public void TheConferenceName_IsReadFromAboveTheHeader()
    {
        var grid = Grid(
            ["", "Preseason", "Solar Conference", "", "", "", "Preseason"],
            ["", "In Conference", "Cloud Division", "", "Ember Division", "", "In Conference"],
            ["", "Playoffs", "Aces", "Bumps", "Orochi", "Legati", "Playoffs"],
            ["", "Match Day 1", "Bumps", "Aces", "Legati", "Orochi", "9/9/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Master", grid);

        Assert.All(fixtures, f => Assert.Equal("Solar Conference", f.Conference));
    }

    /// <summary>
    /// "In Conference" and "Out of Conference" are schedule RULES, written in the label column and
    /// mirrored at the far end of the row. They end in the same word as a conference name and were
    /// picked up as one until this was fixed.
    /// </summary>
    [Fact]
    public void ScheduleRuleLabels_AreNotMistakenForTheConferenceName()
    {
        var grid = Grid(
            ["", "Preseason", "Lunar Conference", "", "Preseason"],
            ["", "Out of Conference", "", "", "Out of Conference"],
            ["", "Playoffs", "Aces", "Bumps", "Playoffs"],
            ["", "Match Day 1", "Bumps", "Aces", "9/9/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Premier", grid);

        Assert.All(fixtures, f => Assert.Equal("Lunar Conference", f.Conference));
    }

    [Fact]
    public void ATierWithNoNamedConferences_LeavesItUnset()
    {
        var (fixtures, _) = SeasonScheduleMapper.Parse("Legend", SimpleTier());

        Assert.All(fixtures, f => Assert.Null(f.Conference));
    }

    /// <summary>Two conferences on one tab, each with its own header row.</summary>
    [Fact]
    public void BothBlocksOnATab_AreRead()
    {
        var grid = Grid(
            ["", "Preseason", "Solar Conference", "", "Preseason"],
            ["", "Playoffs", "Aces", "Bumps", "Playoffs"],
            ["", "Match Day 1", "Bumps", "Aces", "9/9/2026"],
            [""],
            ["", "Preseason", "Lunar Conference", "", "Preseason"],
            ["", "Playoffs", "Kings", "Kirin", "Playoffs"],
            ["", "Match Day 1", "Kirin", "Kings", "9/9/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Master", grid);

        Assert.Equal(4, fixtures.Count);
        Assert.Equal(2, fixtures.Select(f => f.Conference).Distinct().Count());
        Assert.Equal("Lunar Conference", fixtures.First(f => f.Team == "Kings").Conference);
    }

    /// <summary>
    /// Preseason crosses the conferences, so a team's opponent is often only named in the OTHER
    /// block's header. The known-team check has to span the whole tab or every cross-conference
    /// preseason fixture is silently dropped.
    /// </summary>
    [Fact]
    public void CrossConferencePreseasonOpponents_AreAccepted()
    {
        var grid = Grid(
            ["", "Preseason", "Solar Conference", "", "Preseason"],
            ["", "Playoffs", "Aces", "Bumps", "Playoffs"],
            ["", "Preseason 2", "Kings", "Kirin", "8/31/2026"],
            [""],
            ["", "Preseason", "Lunar Conference", "", "Preseason"],
            ["", "Playoffs", "Kings", "Kirin", "Playoffs"],
            ["", "Preseason 2", "Aces", "Bumps", "8/31/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Master", grid);

        Assert.Contains(fixtures, f => f.Team == "Aces" && f.Opponent == "Kings");
        Assert.Contains(fixtures, f => f.Team == "Kings" && f.Opponent == "Aces");
    }

    // ---- gaps and errors in the source ----

    /// <summary>
    /// A real hole in the S27 sheet: one team's cell for Master Match Day 10 is blank, so the
    /// match is stated only from the other side. The pairing is not in doubt, so it is recorded
    /// both ways — and still reported, because a blank cell is worth knowing about.
    /// </summary>
    [Fact]
    public void AFixtureStatedFromOnlyOneSide_IsCompletedAndReported()
    {
        var grid = Grid(
            ["", "Playoffs", "Aces", "Bumps", "Orochi", "Legati", "Playoffs"],
            ["", "Match Day 1", "Bumps", "Aces", "", "Orochi", "9/9/2026"]);

        var (fixtures, warnings) = SeasonScheduleMapper.Parse("Master", grid);

        Assert.Contains(fixtures, f => f.Team == "Legati" && f.Opponent == "Orochi");
        Assert.Contains(fixtures, f => f.Team == "Orochi" && f.Opponent == "Legati");
        Assert.Contains(warnings, w => w.Contains("Orochi") && w.Contains("blank"));
    }

    /// <summary>
    /// The other side of that rule: where a team ALREADY has a match that day, a one-sided entry
    /// is a contradiction rather than an omission, and guessing between two stated fixtures would
    /// be inventing data rather than repairing it.
    /// </summary>
    [Fact]
    public void AContradiction_IsNotSilentlyRepaired()
    {
        var grid = Grid(
            ["", "Playoffs", "Aces", "Bumps", "Orochi", "Playoffs"],
            // Aces says it plays Orochi, but Orochi says it plays Bumps.
            ["", "Match Day 1", "Orochi", "Orochi", "Bumps", "9/9/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Master", grid);

        Assert.DoesNotContain(fixtures, f => f.Team == "Orochi" && f.Opponent == "Aces");
    }

    [Fact]
    public void ATeamScheduledAgainstItself_IsReportedAndDropped()
    {
        var grid = Grid(
            ["", "Playoffs", "Aces", "Bumps", "Playoffs"],
            ["", "Match Day 1", "Aces", "Aces", "9/9/2026"]);

        var (fixtures, warnings) = SeasonScheduleMapper.Parse("Legend", grid);

        Assert.DoesNotContain(fixtures, f => f.Team == f.Opponent);
        Assert.Contains(warnings, w => w.Contains("against itself"));
    }

    // ---- tabs that are not schedules ----

    /// <summary>
    /// The sheet carries working tabs beside the tier ones. They are excluded by what they
    /// contain, not by a hardcoded list — which would go stale the next time a tier is added,
    /// as the league has already done once.
    /// </summary>
    [Fact]
    public void ATabWithNoHeaderRow_YieldsNothing()
    {
        var grid = Grid(
            ["Some planning notes"],
            ["", "a", "b", "c"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Planning", grid);

        Assert.Empty(fixtures);
    }

    [Fact]
    public void AnEmptyTab_YieldsNothing()
    {
        var (fixtures, warnings) = SeasonScheduleMapper.Parse("Imports", Grid());

        Assert.Empty(fixtures);
        Assert.Empty(warnings);
    }

    [Fact]
    public void AnUnrecognisedTierName_IsKeptButNotRanked()
    {
        var grid = Grid(
            ["", "Playoffs", "Aces", "Bumps", "Playoffs"],
            ["", "Match Day 1", "Bumps", "Aces", "9/9/2026"]);

        var (fixtures, _) = SeasonScheduleMapper.Parse("Mythic", grid);

        Assert.All(fixtures, f => Assert.Equal("Mythic", f.Tier));
        Assert.All(fixtures, f => Assert.Null(f.TierNum));
    }
}
