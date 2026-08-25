using GMHub.Core.Domain;
using GMHub.Data.Repositories;
using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

public class TeamStandingsMapperTests
{
    // The real S27 header, trimmed to the columns the mapper reads plus the neighbours that
    // make the single-letter names ambiguous.
    private static readonly string[] Header =
        ["Team", "Tier", "Franchise", "Conf", "Division", "SBV", "TS", "GP", "PWE", "WP",
         "W", "L", "P", "G", "A", "Sv", "S", "S%", "opp_G", "opp_S"];

    private static IReadOnlyList<IReadOnlyList<string>> Grid(params string[][] rows)
        => [Header, .. rows];

    [Fact]
    public void Parse_ReadsARealRow()
    {
        var (rows, warnings) = TeamStandingsMapper.Parse(Grid(
            ["Pixel Picassos", "Elite", "Art Club", "Solar", "N/A", "57.32", "937", "60",
             "0.454", "0.450", "27", "33", "64246", "138", "108", "239", "462", "0.299",
             "155", "475"]));

        Assert.Empty(warnings);
        var r = Assert.Single(rows);
        Assert.Equal("Pixel Picassos", r.Team);
        Assert.Equal(Tier.Elite, r.Tier);
        Assert.Equal("Elite", r.TierText);
        Assert.Equal("Art Club", r.Franchise);
        Assert.Equal("Solar", r.Conference);
        Assert.Equal(60, r.GamesPlayed);
        Assert.Equal(27, r.Wins);
        Assert.Equal(33, r.Losses);
        Assert.Equal(0.450, r.WinPct!.Value, 3);
        Assert.Equal(0.454, r.Pwe!.Value, 3);
        Assert.Equal(57.32, r.Sbv!.Value, 2);
        Assert.Equal(937, r.TeamScore);
        Assert.Equal(64246, r.Points);
        Assert.Equal(138, r.Goals);
        Assert.Equal(239, r.Saves);
        Assert.Equal(462, r.Shots);
        Assert.Equal(0.299, r.ShootingPct!.Value, 3);
        Assert.Equal(155, r.GoalsAgainst);
        Assert.Equal(475, r.ShotsAgainst);
    }

    [Fact]
    public void Parse_TreatsNotApplicableDivisionAsNoDivision()
    {
        var (rows, _) = TeamStandingsMapper.Parse(Grid(
            ["Pixel Picassos", "Elite", "Art Club", "Solar", "N/A", "", "", "", "", "",
             "", "", "", "", "", "", "", "", "", ""]));

        Assert.Null(Assert.Single(rows).Division);
    }

    /// <summary>
    /// The whole reason the mapper matches header names exactly. Under a "contains" or
    /// prefix test, S/Sv/SBV/S% and P/PWE and G/GP all collide, and every one of them would
    /// land in the wrong field without ever failing.
    /// </summary>
    [Fact]
    public void Parse_DoesNotConfuseTheSingleLetterColumns()
    {
        var (rows, _) = TeamStandingsMapper.Parse(Grid(
            ["T", "Elite", "F", "C", "D", "11", "22", "33", "0.44", "0.55",
             "6", "7", "88", "9", "10", "12", "13", "0.14", "15", "16"]));

        var r = Assert.Single(rows);
        Assert.Equal(11, r.Sbv);           // SBV, not S
        Assert.Equal(22, r.TeamScore);     // TS
        Assert.Equal(33, r.GamesPlayed);   // GP, not G
        Assert.Equal(0.44, r.Pwe!.Value, 2);   // PWE, not P
        Assert.Equal(88, r.Points);        // P
        Assert.Equal(9, r.Goals);          // G
        Assert.Equal(12, r.Saves);         // Sv
        Assert.Equal(13, r.Shots);         // S
        Assert.Equal(0.14, r.ShootingPct!.Value, 2); // S%
    }

    [Fact]
    public void Parse_NormalisesPercentagesWrittenAsWholeNumbers()
    {
        var (rows, _) = TeamStandingsMapper.Parse(Grid(
            ["T", "Elite", "F", "C", "D", "", "", "", "", "45.0%",
             "", "", "", "", "", "", "", "29.9", "", ""]));

        var r = Assert.Single(rows);
        Assert.Equal(0.450, r.WinPct!.Value, 3);
        Assert.Equal(0.299, r.ShootingPct!.Value, 3);
    }

    [Fact]
    public void Parse_KeepsTheSameTeamNameOncePerTier()
    {
        var (rows, _) = TeamStandingsMapper.Parse(Grid(
            ["Squids", "Elite", "F", "C", "D", "", "", "1", "", "", "", "", "", "", "", "", "", "", "", ""],
            ["Squids", "Master", "F", "C", "D", "", "", "2", "", "", "", "", "", "", "", "", "", "", "", ""],
            ["Squids", "Elite", "F", "C", "D", "", "", "9", "", "", "", "", "", "", "", "", "", "", "", ""]));

        Assert.Equal(2, rows.Count);
        Assert.Equal([1, 2], rows.Select(r => r.GamesPlayed).ToArray());
    }

    [Fact]
    public void Parse_WarnsRatherThanGuessingWhenTheTeamColumnIsMissing()
    {
        var (rows, warnings) = TeamStandingsMapper.Parse(
            [["Squad", "Tier"], ["Pixel Picassos", "Elite"]]);

        Assert.Empty(rows);
        Assert.Contains(warnings, w => w.Contains("no Team column"));
    }
}

public class StandingsFingerprintTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"gmhub-fp-{Guid.NewGuid():N}.db");
    private readonly Microsoft.Data.Sqlite.SqliteConnection _db;

    public StandingsFingerprintTests()
    {
        GMHub.Data.DbInitializer.Initialize($"Data Source={_path}");
        _db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_path}");
        _db.Open();
    }

    public void Dispose()
    {
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    private static StandingRow Row(string team, int gp, int w, int l, int goals, int shots)
        => new(team, 3, "Elite", "Some Franchise", "Solar", null,
               gp, w, l, null, null, null, null, null, goals, null, null, shots, null, null, null);

    /// <summary>
    /// The in-memory signature and the one recomputed from stored rows have to agree exactly,
    /// or the preseason-copy check quietly stops matching and a duplicated season slips in.
    /// </summary>
    [Fact]
    public void StoredFingerprint_MatchesTheOneComputedFromTheParsedRows()
    {
        var rows = new[] { Row("A", 64, 45, 19, 175, 460), Row("B", 64, 19, 45, 100, 380) };
        var expected = StandingsRepository.StandingsFingerprint(rows);

        using (var tx = _db.BeginTransaction())
        {
            StandingsRepository.ReplaceStandingsForSeason(_db, tx, "S26", rows, "now");
            tx.Commit();
        }

        var stored = StandingsRepository.StoredStandingsFingerprints(_db);
        Assert.Equal(expected, stored["S26"]);
    }

    [Fact]
    public void StoredFingerprint_TreatsMissingFiguresAsZeroTheSameWayTheParsedOneDoes()
    {
        var rows = new[]
        {
            new StandingRow("A", 3, "Elite", null, null, null,
                null, null, null, null, null, null, null, null, null, null, null, null, null, null, null)
        };
        var expected = StandingsRepository.StandingsFingerprint(rows);

        using (var tx = _db.BeginTransaction())
        {
            StandingsRepository.ReplaceStandingsForSeason(_db, tx, "S26", rows, "now");
            tx.Commit();
        }

        Assert.Equal(expected, StandingsRepository.StoredStandingsFingerprints(_db)["S26"]);
    }

    /// <summary>A copied sheet is only detectable because two seasons produce the same signature.</summary>
    [Fact]
    public void TwoSeasonsHoldingIdenticalResults_ProduceTheSameFingerprint()
    {
        var rows = new[] { Row("A", 64, 45, 19, 175, 460) };
        using (var tx = _db.BeginTransaction())
        {
            StandingsRepository.ReplaceStandingsForSeason(_db, tx, "S26", rows, "now");
            StandingsRepository.ReplaceStandingsForSeason(_db, tx, "S27", rows, "now");
            tx.Commit();
        }

        var stored = StandingsRepository.StoredStandingsFingerprints(_db);
        Assert.Equal(stored["S26"], stored["S27"]);
    }

    [Fact]
    public void DeleteStandingsSeason_RemovesItsStandingsAndSchedule()
    {
        using (var tx = _db.BeginTransaction())
        {
            StandingsRepository.ReplaceStandingsForSeason(_db, tx, "S27", [Row("A", 1, 1, 0, 1, 1)], "now");
            StandingsRepository.ReplaceScheduleForSeason(_db, tx, "S27",
                [new MatchRow(3, "Elite", 1, "A", "B", 4, 3, 1, 9, 5)], "now");
            tx.Commit();
        }

        StandingsRepository.DeleteStandingsSeason(_db, "S27");

        Assert.Empty(StandingsRepository.LoadedStandingsSeasons(_db));
        Assert.Empty(StandingsRepository.LoadedScheduleSeasons(_db));
    }
}

public class ScheduleMapperTests
{
    private static readonly string[] Header =
        ["RSC ID", "Name", "Tier", "Team", "Team Against", "Match #", "Game #",
         "Win", "Loss", "MVP", "tm_G", "opp_G"];

    /// <summary>Three player rows for one side of one game, exactly as the sheet writes it.</summary>
    private static string[][] Side(
        string team, string opp, int match, int game, bool won, int gf, int ga)
        => Enumerable.Range(1, 3).Select(i => new[]
        {
            $"RSC00000{i}", $"p{i}", "Premier", team, opp, match.ToString(), game.ToString(),
            won ? "1" : "", won ? "" : "1", "0", gf.ToString(), ga.ToString()
        }).ToArray();

    [Fact]
    public void Parse_CollapsesPlayerRowsIntoOneResultPerGame()
    {
        // One match, two games, both won — six player rows per game.
        var (rows, warnings) = ScheduleMapper.Parse([
            Header,
            .. Side("Long Beards", "Double Mint", 1, 1, won: true, gf: 4, ga: 2),
            .. Side("Long Beards", "Double Mint", 1, 2, won: true, gf: 3, ga: 1)]);

        Assert.Empty(warnings);
        var r = Assert.Single(rows);
        Assert.Equal("Long Beards", r.Team);
        Assert.Equal("Double Mint", r.Opponent);
        Assert.Equal(1, r.MatchNumber);
        Assert.Equal(Tier.Premier, r.Tier);
        Assert.Equal(2, r.Games);
        Assert.Equal(2, r.Wins);
        Assert.Equal(0, r.Losses);
        // 4+3, NOT 21 — the whole point of folding per game before summing.
        Assert.Equal(7, r.GoalsFor);
        Assert.Equal(3, r.GoalsAgainst);
    }

    [Fact]
    public void Parse_RecordsBothSidesOfAMatchSeparately()
    {
        var (rows, _) = ScheduleMapper.Parse([
            Header,
            .. Side("Long Beards", "Double Mint", 1, 1, won: true, gf: 4, ga: 2),
            .. Side("Double Mint", "Long Beards", 1, 1, won: false, gf: 2, ga: 4)]);

        Assert.Equal(2, rows.Count);
        var beards = rows.Single(r => r.Team == "Long Beards");
        var mint = rows.Single(r => r.Team == "Double Mint");
        Assert.Equal(1, beards.Wins);
        Assert.Equal(0, beards.Losses);
        Assert.Equal(0, mint.Wins);
        Assert.Equal(1, mint.Losses);
        Assert.Equal(beards.GoalsFor, mint.GoalsAgainst);
    }

    [Fact]
    public void Parse_SplitsAMatchThatGoesBothWays()
    {
        var (rows, _) = ScheduleMapper.Parse([
            Header,
            .. Side("A", "B", 3, 1, won: true, gf: 5, ga: 1),
            .. Side("A", "B", 3, 2, won: false, gf: 0, ga: 2),
            .. Side("A", "B", 3, 3, won: true, gf: 2, ga: 1)]);

        var r = Assert.Single(rows);
        Assert.Equal(3, r.Games);
        Assert.Equal(2, r.Wins);
        Assert.Equal(1, r.Losses);
        Assert.Equal(7, r.GoalsFor);
        Assert.Equal(4, r.GoalsAgainst);
    }

    /// <summary>
    /// A played game with no result flag stays counted as played. Deriving losses as
    /// (games - wins) would score it as a loss on the strength of a blank cell.
    /// </summary>
    [Fact]
    public void Parse_DoesNotInventALossFromABlankResult()
    {
        var (rows, _) = ScheduleMapper.Parse([
            Header,
            ["RSC1", "p", "Premier", "A", "B", "1", "1", "1", "", "0", "3", "1"],
            ["RSC1", "p", "Premier", "A", "B", "1", "2", "", "", "0", "1", "1"]]);

        var r = Assert.Single(rows);
        Assert.Equal(2, r.Games);
        Assert.Equal(1, r.Wins);
        Assert.Equal(0, r.Losses);
    }

    [Fact]
    public void Parse_KeepsMatchesInDifferentTiersApart()
    {
        var (rows, _) = ScheduleMapper.Parse([
            Header,
            ["RSC1", "p", "Premier", "A", "B", "1", "1", "1", "", "0", "3", "1"],
            ["RSC2", "q", "Master", "A", "B", "1", "1", "", "1", "0", "1", "3"]]);

        // Same team names and same match number — only the tier separates them, so folding
        // on the key without the tier would merge two unrelated matches into one.
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.Tier == Tier.Premier && r.Wins == 1 && r.Losses == 0);
        Assert.Contains(rows, r => r.Tier == Tier.Master && r.Wins == 0 && r.Losses == 1);
    }

    [Fact]
    public void Parse_ReportsMissingGoalsAsUnknownRatherThanZero()
    {
        var (rows, _) = ScheduleMapper.Parse([
            ["RSC ID", "Tier", "Team", "Team Against", "Match #", "Game #", "Win", "Loss"],
            ["RSC1", "Premier", "A", "B", "1", "1", "1", ""]]);

        var r = Assert.Single(rows);
        Assert.Null(r.GoalsFor);
        Assert.Null(r.GoalsAgainst);
        Assert.Equal(1, r.Wins);
    }

    /// <summary>
    /// Real corruption from the S27 sheet: Garlic Knots and Super Clusters are each recorded
    /// as playing themselves. A self-match is impossible, and folding it produces a fixture
    /// that never happened.
    /// </summary>
    [Fact]
    public void Parse_DropsATeamPlayingItselfAndSaysSo()
    {
        var (rows, warnings) = ScheduleMapper.Parse([
            Header,
            ["RSC1", "p", "Amateur", "Garlic Knots", "Garlic Knots", "12", "1", "1", "", "0", "3", "1"],
            ["RSC2", "q", "Amateur", "Garlic Knots", "Stream Rascals", "12", "1", "1", "", "0", "3", "1"]]);

        var r = Assert.Single(rows);
        Assert.Equal("Stream Rascals", r.Opponent);
        Assert.Contains(warnings, w => w.Contains("against itself"));
    }

    /// <summary>Real corruption from the S27 sheet: Ocelots' match 3 opponent is "#N/A".</summary>
    [Theory]
    [InlineData("#N/A")]
    [InlineData("#REF!")]
    [InlineData("#VALUE!")]
    [InlineData("#DIV/0!")]
    public void Parse_DropsRowsWhoseTeamCellIsAFailedFormula(string broken)
    {
        var (rows, warnings) = ScheduleMapper.Parse([
            Header,
            ["RSC1", "p", "Rival", "Ocelots", broken, "3", "1", "1", "", "0", "3", "1"],
            ["RSC2", "q", "Rival", "Ocelots", "Hippos", "3", "1", "1", "", "0", "3", "1"]]);

        var r = Assert.Single(rows);
        Assert.Equal("Hippos", r.Opponent);
        Assert.Contains(warnings, w => w.Contains("spreadsheet error"));
    }

    /// <summary>
    /// Real corruption from the S27 sheet: Insider Traders' match 11 names two opponents.
    /// Unlike the cases above there is no way to tell which is correct, so both survive and
    /// the conflict is reported instead of being resolved by guessing.
    /// </summary>
    [Fact]
    public void Parse_KeepsAContradictoryMatchButReportsIt()
    {
        var (rows, warnings) = ScheduleMapper.Parse([
            Header,
            ["RSC1", "p", "Challenger", "Insider Traders", "Aasimar", "11", "1", "1", "", "0", "3", "1"],
            ["RSC2", "q", "Challenger", "Insider Traders", "Chew Toys", "11", "2", "", "1", "0", "1", "3"]]);

        Assert.Equal(2, rows.Count);
        Assert.Contains(warnings, w =>
            w.Contains("Insider Traders") && w.Contains("Aasimar") && w.Contains("Chew Toys"));
    }

    [Fact]
    public void Parse_WarnsWhenTheMatchColumnsAreMissing()
    {
        var (rows, warnings) = ScheduleMapper.Parse(
            [["RSC ID", "Name", "Tier", "Team"], ["RSC1", "p", "Premier", "A"]]);

        Assert.Empty(rows);
        Assert.Contains(warnings, w => w.Contains("game_Data"));
    }
}

