using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// The longlist and the scouting behind it.
///
/// The rule these tests hold in place is that a scout's rating is stored exactly as typed and
/// every score on screen is worked out from those rows. That is what lets the way scores are
/// combined change later without anything a scout entered being lost.
/// </summary>
public class LonglistRepositoryTests : IDisposable
{
    private const string Franchise = "Tyrants of the Sea";
    private readonly string _dbPath;
    private readonly SqliteConnection _db;

    public LonglistRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gmhub_ll_{Guid.NewGuid():N}.db");
        DbInitializer.Initialize($"Data Source={_dbPath}");
        _db = new SqliteConnection($"Data Source={_dbPath}");
        _db.Open();
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private LonglistEntry Only() => Assert.Single(LonglistRepository.List(_db, Franchise));

    private long AddPlayer(string name = "Kestrel", string? rscId = null)
    {
        Assert.True(LonglistRepository.Add(_db, Franchise, rscId, name));
        return LonglistRepository.List(_db, Franchise).Single(e => e.PlayerName == name).EntryId;
    }

    [Fact]
    public void APlayerIsOnTheLonglistOnce()
    {
        Assert.True(LonglistRepository.Add(_db, Franchise, "RSC1", "Kestrel"));
        // The same player again — even under a new name, since the RSC ID is what identifies them.
        Assert.False(LonglistRepository.Add(_db, Franchise, "RSC1", "Kestrel renamed"));

        Assert.Equal("Kestrel", Only().PlayerName);
    }

    [Fact]
    public void ANewPlayerHasNoScoresRatherThanZeros()
    {
        AddPlayer();

        var e = Only();
        Assert.All(e.Scores, s => Assert.Null(s));
        Assert.Null(e.Overall);
        Assert.Equal(0, e.ScoutCount);
    }

    [Fact]
    public void ACategoryScoreIsTheAverageOfTheScoutsWhoRatedIt()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "defRotations", 3);
        LonglistRepository.SetRating(_db, id, "Dace", "defRotations", 5);

        var e = Only();
        Assert.Equal(4.0, e.Scores[1]);
        Assert.Equal(2, e.ScoutCount);
    }

    /// <summary>A scout who skipped a category has no opinion on it. Counting that as a zero
    /// would punish the player for the scout's silence.</summary>
    [Fact]
    public void AScoutWhoLeftACategoryBlankIsNotCountedInIt()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "possession", 8);
        LonglistRepository.SetRating(_db, id, "Marlow", "personality", 6);
        LonglistRepository.SetRating(_db, id, "Dace", "possession", 4);

        var e = Only();
        Assert.Equal(6.0, e.Scores[0]);   // both rated it
        Assert.Equal(6.0, e.Scores[3]);   // only Marlow did, so it is his number
        Assert.Null(e.Scores[1]);         // nobody did
    }

    /// <summary>Overall averages the category scores, not every rating pooled together, so a
    /// category three scouts rated does not outweigh one a single scout rated.</summary>
    [Fact]
    public void OverallIsTheAverageOfTheCategoryScores()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "possession", 10);
        LonglistRepository.SetRating(_db, id, "Dace", "possession", 10);
        LonglistRepository.SetRating(_db, id, "Rook", "possession", 10);
        LonglistRepository.SetRating(_db, id, "Marlow", "personality", 4);

        // Categories are 10 and 4, so 7 — pooling the four ratings would give 8.5.
        Assert.Equal(7.0, Only().Overall);
    }

    [Fact]
    public void TheRawRatingIsStoredAsTyped_EvenOnceAveraged()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "offRotations", 9);
        LonglistRepository.SetRating(_db, id, "Dace", "offRotations", 2);

        var sheets = Only().Sheets;
        Assert.Equal(9, sheets.Single(s => s.Scout == "Marlow").OffRotations);
        Assert.Equal(2, sheets.Single(s => s.Scout == "Dace").OffRotations);
    }

    [Fact]
    public void ARatingCanBeChangedAndCleared_WithoutTouchingTheOthers()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "possession", 5);
        LonglistRepository.SetRating(_db, id, "Marlow", "personality", 7);

        LonglistRepository.SetRating(_db, id, "Marlow", "possession", 8);
        Assert.Equal(8.0, Only().Scores[0]);

        LonglistRepository.SetRating(_db, id, "Marlow", "possession", null);
        var e = Only();
        Assert.Null(e.Scores[0]);
        Assert.Equal(7.0, e.Scores[3]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void ARatingOutsideOneToTenIsRefused(long value)
    {
        var id = AddPlayer();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LonglistRepository.SetRating(_db, id, "Marlow", "possession", value));
    }

    [Fact]
    public void AnUnknownCategoryIsRefused()
    {
        var id = AddPlayer();
        // The category picks a column, so anything not on the list must never reach the SQL.
        Assert.Throws<ArgumentException>(() =>
            LonglistRepository.SetRating(_db, id, "Marlow", "possession = 10; --", 5));
    }

    [Fact]
    public void ANoteAloneIsNotScouting()
    {
        var id = AddPlayer();
        LonglistRepository.SetNote(_db, id, "Marlow", "Reads the play early.");

        var e = Only();
        Assert.Equal(0, e.ScoutCount);
        Assert.Equal("Reads the play early.", Assert.Single(e.Sheets).Note);
    }

    [Fact]
    public void ANoteAndRatingsFromOneScoutShareASheet()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "possession", 6);
        LonglistRepository.SetNote(_db, id, "Marlow", "Quiet in comms.");

        var sheet = Assert.Single(Only().Sheets);
        Assert.Equal(6, sheet.Possession);
        Assert.Equal("Quiet in comms.", sheet.Note);
    }

    [Fact]
    public void DesignationAndRoundAreSetAndCleared()
    {
        var id = AddPlayer();
        LonglistRepository.SetDesignation(_db, id, "sign");
        LonglistRepository.SetTargetRound(_db, id, 2);
        Assert.Equal("sign", Only().Designation);
        Assert.Equal(2, Only().TargetRound);

        LonglistRepository.SetDesignation(_db, id, null);
        LonglistRepository.SetTargetRound(_db, id, null);
        Assert.Null(Only().Designation);
        Assert.Null(Only().TargetRound);
    }

    [Fact]
    public void AnUnknownDesignationIsRefused()
    {
        var id = AddPlayer();
        Assert.Throws<ArgumentException>(() => LonglistRepository.SetDesignation(_db, id, "offer"));
        // Priority is a separate mark now, not a designation.
        Assert.Throws<ArgumentException>(() => LonglistRepository.SetDesignation(_db, id, "priority"));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("sign")]
    public void PrioritySitsBesideDraftOrSign(string designation)
    {
        var id = AddPlayer();
        LonglistRepository.SetDesignation(_db, id, designation);
        LonglistRepository.SetPriority(_db, id, true);

        Assert.Equal(designation, Only().Designation);
        Assert.Equal(1, Only().Priority);

        // And in the other order: choosing what to do does not drop the priority mark.
        LonglistRepository.SetDesignation(_db, id, designation == "draft" ? "sign" : "draft");
        Assert.Equal(1, Only().Priority);
    }

    [Fact]
    public void MarkingAPlayerDndDropsTheirPriority()
    {
        var id = AddPlayer();
        LonglistRepository.SetDesignation(_db, id, "draft");
        LonglistRepository.SetPriority(_db, id, true);

        LonglistRepository.SetDesignation(_db, id, "dnd");

        Assert.Equal("dnd", Only().Designation);
        Assert.Equal(0, Only().Priority);
    }

    [Fact]
    public void MarkingADndPlayerAPriorityLiftsTheDnd()
    {
        var id = AddPlayer();
        LonglistRepository.SetDesignation(_db, id, "dnd");

        LonglistRepository.SetPriority(_db, id, true);

        Assert.Null(Only().Designation);
        Assert.Equal(1, Only().Priority);
    }

    [Fact]
    public void DraftSignAndDndReplaceOneAnother()
    {
        var id = AddPlayer();
        LonglistRepository.SetDesignation(_db, id, "sign");
        LonglistRepository.SetDesignation(_db, id, "dnd");
        Assert.Equal("dnd", Only().Designation);

        LonglistRepository.SetDesignation(_db, id, "draft");
        Assert.Equal("draft", Only().Designation);
    }

    [Fact]
    public void TakingPriorityOffLeavesTheDesignationAlone()
    {
        var id = AddPlayer();
        LonglistRepository.SetDesignation(_db, id, "sign");
        LonglistRepository.SetPriority(_db, id, true);
        LonglistRepository.SetPriority(_db, id, false);

        Assert.Equal("sign", Only().Designation);
        Assert.Equal(0, Only().Priority);
    }

    [Fact]
    public void RemovingAPlayerTakesTheirRatingsToo()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "possession", 6);

        LonglistRepository.Remove(_db, id);

        Assert.Empty(LonglistRepository.List(_db, Franchise));
        Assert.Equal(0, _db.ExecuteScalar<long>("SELECT COUNT(*) FROM scout_ratings;"));
    }

    [Fact]
    public void ThePlayerCardCarriesPoolFactsAndShortlistMembership()
    {
        _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, tier_id, base_mmr, current_mmr,
                                     keeper_round, contract_status, is_captain, synced_at)
            VALUES ('RSC1', 'Kestrel', 2, 1500, 1512, 2, 'Free Agent', 0, 'now');
            """);
        AddPlayer("Kestrel", "RSC1");
        Assert.Equal(0, Only().OnShortlist);

        ShortlistRepository.Add(_db, Franchise, 2, "RSC1", "Kestrel", placed: false);

        var e = Only();
        Assert.Equal(1512, e.Mmr);
        Assert.Equal(2, e.KeeperRound);
        Assert.Equal(2, e.TierId);
        Assert.Equal(1, e.OnShortlist);
    }

    [Fact]
    public void AnotherFranchisesLonglistIsNotShown()
    {
        LonglistRepository.Add(_db, "Art Club", null, "Theirs");
        AddPlayer("Mine");

        Assert.Equal("Mine", Only().PlayerName);
    }

    // ---- logging in ----

    [Fact]
    public void LoggingInClaimsTheRatingsMadeBeforehand()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, LonglistRepository.LocalScout, "possession", 7);

        LonglistRepository.NameScout(_db, "1234567890", "dyl");
        Assert.Equal(1, LonglistRepository.ClaimLocalRatings(_db, "1234567890"));

        var sheet = Assert.Single(Only().Sheets);
        Assert.Equal("1234567890", sheet.Scout);
        Assert.Equal("dyl", sheet.ScoutName);   // the name is shown, never the id
        Assert.Equal(7, sheet.Possession);
    }

    /// <summary>Two sheets for one player cannot be merged without picking between numbers,
    /// so the one already under the scout's name stands and the other is left alone.</summary>
    [Fact]
    public void ClaimingNeverOverwritesASheetTheScoutAlreadyHas()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "1234567890", "possession", 9);
        LonglistRepository.SetRating(_db, id, LonglistRepository.LocalScout, "possession", 3);

        Assert.Equal(0, LonglistRepository.ClaimLocalRatings(_db, "1234567890"));

        var sheets = Only().Sheets;
        Assert.Equal(9, sheets.Single(s => s.Scout == "1234567890").Possession);
        Assert.Equal(3, sheets.Single(s => s.Scout == LonglistRepository.LocalScout).Possession);
    }

    [Fact]
    public void AScoutWithNoRecordedNameIsShownByTheirKey()
    {
        var id = AddPlayer();
        LonglistRepository.SetRating(_db, id, "Marlow", "possession", 5);

        Assert.Equal("Marlow", Assert.Single(Only().Sheets).ScoutName);
    }
}
