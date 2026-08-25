using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

public class ShortlistRepositoryTests : IDisposable
{
    private const string Franchise = "Tyrants of the Sea";
    private const int TierId = 1; // Premier
    private readonly string _dbPath;
    private readonly SqliteConnection _db;

    public ShortlistRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gmhub_sl_{Guid.NewGuid():N}.db");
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

    // ---- the triage queue ----

    [Fact]
    public void Add_Unplaced_LandsInTheQueueRatherThanTheRanking()
    {
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC1", "A", placed: false);

        var entry = Assert.Single(ShortlistRepository.List(_db, Franchise, TierId, null));
        Assert.Equal(0, entry.Placed);
    }

    /// <summary>
    /// The distinction the queue exists for: an unplaced entry must never sit above someone
    /// deliberately ranked, whatever rank number it happens to hold.
    /// </summary>
    [Fact]
    public void List_KeepsUnplacedEntriesBelowEverythingRanked()
    {
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC1", "Ranked one", placed: true);
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC2", "Queued", placed: false);
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC3", "Ranked two", placed: true);

        var names = ShortlistRepository.List(_db, Franchise, TierId, null)
            .Select(e => e.PlayerName).ToList();

        Assert.Equal(["Ranked one", "Ranked two", "Queued"], names);
    }

    [Fact]
    public void Place_MovesAnEntryIntoTheRankingAtTheChosenPosition()
    {
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC1", "A", placed: true);
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC2", "B", placed: true);
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC3", "New", placed: false);

        var queued = ShortlistRepository.List(_db, Franchise, TierId, null).Single(e => e.Placed == 0);
        ShortlistRepository.Place(_db, queued.EntryId, 2);

        var after = ShortlistRepository.List(_db, Franchise, TierId, null);
        Assert.Equal(["A", "New", "B"], after.Select(e => e.PlayerName));
        Assert.All(after, e => Assert.Equal(1, e.Placed));
        // Ranks stay a contiguous 1..n, which the unique index depends on.
        Assert.Equal([1, 2, 3], after.Select(e => e.Rank));
    }

    /// <summary>
    /// The very first placement, into an empty ranking.
    ///
    /// This is the case the Roster Planner made impossible to reach: the position picker was a
    /// dropdown whose only option, with nothing yet ranked, was "1" — and an already-selected
    /// option fires no change event, so nothing was ever sent. The repository was always fine,
    /// which is exactly why no test here caught it; this one pins the boundary the view has to
    /// be able to reach.
    /// </summary>
    [Fact]
    public void Place_TheFirstEntryIntoAnEmptyRanking_Works()
    {
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC1", "First one", placed: false);

        var queued = ShortlistRepository.List(_db, Franchise, TierId, null).Single();
        Assert.Equal(0, queued.Placed);

        ShortlistRepository.Place(_db, queued.EntryId, 1);

        var after = Assert.Single(ShortlistRepository.List(_db, Franchise, TierId, null));
        Assert.Equal(1, after.Placed);
        Assert.Equal(1, after.Rank);
    }

    /// <summary>
    /// Placing "at the bottom" is one past the current last rank — the rank the planner's
    /// one-click place button sends.
    /// </summary>
    [Fact]
    public void Place_OnePastTheLastRank_PutsThemAtTheBottom()
    {
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC1", "A", placed: true);
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC2", "B", placed: true);
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC3", "Newest", placed: false);

        var queued = ShortlistRepository.List(_db, Franchise, TierId, null).Single(e => e.Placed == 0);
        ShortlistRepository.Place(_db, queued.EntryId, 3);   // two ranked, so the bottom is 3

        var after = ShortlistRepository.List(_db, Franchise, TierId, null);
        Assert.Equal(["A", "B", "Newest"], after.Select(e => e.PlayerName));
        Assert.Equal([1, 2, 3], after.Select(e => e.Rank));
        Assert.All(after, e => Assert.Equal(1, e.Placed));
    }

    /// <summary>
    /// Working through the queue one at a time, each onto the bottom — the ordinary way the
    /// "not placed" section gets emptied. Every one of them must end up ranked, in order.
    /// </summary>
    [Fact]
    public void PlacingTheWholeQueue_OneAtATime_EmptiesIt()
    {
        foreach (var (id, name) in new[] { ("RSC1", "A"), ("RSC2", "B"), ("RSC3", "C") })
            ShortlistRepository.Add(_db, Franchise, TierId, id, name, placed: false);

        for (var i = 0; i < 3; i++)
        {
            var queue = ShortlistRepository.List(_db, Franchise, TierId, null)
                .Where(e => e.Placed == 0).ToList();
            var ranked = ShortlistRepository.List(_db, Franchise, TierId, null).Count(e => e.Placed == 1);
            ShortlistRepository.Place(_db, queue[0].EntryId, ranked + 1);
        }

        var after = ShortlistRepository.List(_db, Franchise, TierId, null);
        Assert.All(after, e => Assert.Equal(1, e.Placed));
        Assert.Equal(["A", "B", "C"], after.Select(e => e.PlayerName));
        Assert.Equal([1, 2, 3], after.Select(e => e.Rank));
    }

    [Fact]
    public void Unplace_SendsAnEntryBackToTheQueueWithoutLosingIt()
    {
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC1", "A", placed: true);
        var entry = ShortlistRepository.List(_db, Franchise, TierId, null).Single();

        ShortlistRepository.Unplace(_db, entry.EntryId);

        var after = Assert.Single(ShortlistRepository.List(_db, Franchise, TierId, null));
        Assert.Equal("A", after.PlayerName);
        Assert.Equal(0, after.Placed);
    }

    [Fact]
    public void Place_AtTheEnd_IsAllowed()
    {
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC1", "A", placed: true);
        ShortlistRepository.Add(_db, Franchise, TierId, "RSC2", "New", placed: false);

        var queued = ShortlistRepository.List(_db, Franchise, TierId, null).Single(e => e.Placed == 0);
        ShortlistRepository.Place(_db, queued.EntryId, 2);

        Assert.Equal(["A", "New"],
            ShortlistRepository.List(_db, Franchise, TierId, null).Select(e => e.PlayerName));
    }

    private void Seed(params string[] names)
    {
        foreach (var n in names) ShortlistRepository.Add(_db, Franchise, TierId, rscId: null, playerName: n);
    }

    [Fact]
    public void Add_RefusesTheSamePlayerTwice_ByRscId()
    {
        Assert.True(ShortlistRepository.Add(_db, Franchise, TierId, "RSC001", "flash."));
        Assert.False(ShortlistRepository.Add(_db, Franchise, TierId, "RSC001", "flash."));

        // A rename still counts as the same player, because RSC ID is the identity.
        Assert.False(ShortlistRepository.Add(_db, Franchise, TierId, "RSC001", "flash (renamed)"));

        Assert.Single(ShortlistRepository.List(_db, Franchise, TierId, "S26"));
        AssertRanksAreContiguous();
    }

    [Fact]
    public void Add_RefusesTheSameFreeTextTargetTwice()
    {
        Assert.True(ShortlistRepository.Add(_db, Franchise, TierId, rscId: null, playerName: "Unlisted DE"));
        Assert.False(ShortlistRepository.Add(_db, Franchise, TierId, rscId: null, playerName: "Unlisted DE"));
        Assert.Single(ShortlistRepository.List(_db, Franchise, TierId, "S26"));
    }

    [Fact]
    public void Add_SamePlayerOnADifferentTeamIsAllowed()
    {
        // Shortlists are per-team, so the same target can be considered for two tiers.
        Assert.True(ShortlistRepository.Add(_db, Franchise, TierId, "RSC001", "flash."));
        Assert.True(ShortlistRepository.Add(_db, Franchise, tierId: 2, rscId: "RSC001", playerName: "flash."));
    }

    [Fact]
    public void SearchPool_ExcludesPlayersAlreadyOnThisShortlist()
    {
        _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, franchise_name, tier_id, current_mmr, contract_status, is_captain, synced_at)
            VALUES ('RSC001', 'Squirrel', 'Tyrants of the Sea', 4, 1375, 'Rostered', 0, 'now'),
                   ('RSC002', 'Squashy',  'Mach Velocity',      3, 1525, 'Rostered', 0, 'now');
            """);

        var before = ShortlistRepository.SearchPool(_db, Franchise, TierId, "Squ", "S26");
        Assert.Equal(2, before.Count);
        // The player's CURRENT tier comes back for display.
        Assert.Equal("Veteran", before.Single(p => p.PlayerName == "Squirrel").Tier);

        ShortlistRepository.Add(_db, Franchise, TierId, "RSC001", "Squirrel");

        var after = ShortlistRepository.SearchPool(_db, Franchise, TierId, "Squ", "S26");
        Assert.Equal(["Squashy"], after.Select(p => p.PlayerName));
    }

    private List<string> Order() =>
        ShortlistRepository.List(_db, Franchise, TierId, sbvSeason: "S26").Select(e => e.PlayerName).ToList();

    [Fact]
    public void Add_AppendsInOrderStartingAtRankOne()
    {
        Seed("flash.", "Stormy Wormy.", "maj");

        var entries = ShortlistRepository.List(_db, Franchise, TierId, "S26");
        Assert.Equal([1, 2, 3], entries.Select(e => e.Rank));
        Assert.Equal(["flash.", "Stormy Wormy.", "maj"], entries.Select(e => e.PlayerName));
    }

    [Fact]
    public void Reorder_MovingUp_ShiftsTheEntriesItPasses()
    {
        Seed("A", "B", "C", "D", "E");
        var e = ShortlistRepository.List(_db, Franchise, TierId, "S26");
        var eId = e.Single(x => x.PlayerName == "E").EntryId;

        ShortlistRepository.Reorder(_db, eId, newRank: 2);

        Assert.Equal(["A", "E", "B", "C", "D"], Order());
        AssertRanksAreContiguous();
    }

    [Fact]
    public void Reorder_MovingDown_ShiftsTheEntriesItPasses()
    {
        Seed("A", "B", "C", "D", "E");
        var aId = ShortlistRepository.List(_db, Franchise, TierId, "S26").Single(x => x.PlayerName == "A").EntryId;

        ShortlistRepository.Reorder(_db, aId, newRank: 4);

        Assert.Equal(["B", "C", "D", "A", "E"], Order());
        AssertRanksAreContiguous();
    }

    [Fact]
    public void Reorder_ClampsOutOfRangeRanks()
    {
        Seed("A", "B", "C");
        var cId = ShortlistRepository.List(_db, Franchise, TierId, "S26").Single(x => x.PlayerName == "C").EntryId;

        ShortlistRepository.Reorder(_db, cId, newRank: -5);
        Assert.Equal(["C", "A", "B"], Order());

        ShortlistRepository.Reorder(_db, cId, newRank: 99);
        Assert.Equal(["A", "B", "C"], Order());
        AssertRanksAreContiguous();
    }

    [Fact]
    public void Remove_ClosesTheRankGap()
    {
        Seed("A", "B", "C", "D");
        var bId = ShortlistRepository.List(_db, Franchise, TierId, "S26").Single(x => x.PlayerName == "B").EntryId;

        ShortlistRepository.Remove(_db, bId);

        Assert.Equal(["A", "C", "D"], Order());
        AssertRanksAreContiguous();
    }

    [Fact]
    public void TopFour_AreThePlannedRoster_AndSurviveReordering()
    {
        // The whole point of ranking: whoever sits at 1-4 is the planned roster, so a
        // reorder that crosses the line must change who is planned.
        Seed("P1", "P2", "P3", "P4", "Depth1", "Depth2");
        var depthId = ShortlistRepository.List(_db, Franchise, TierId, "S26").Single(x => x.PlayerName == "Depth2").EntryId;

        Assert.Equal(["P1", "P2", "P3", "P4"], Order().Take(4));

        ShortlistRepository.Reorder(_db, depthId, newRank: 1);

        Assert.Equal(["Depth2", "P1", "P2", "P3"], Order().Take(4));
        Assert.DoesNotContain("P4", Order().Take(4));
        AssertRanksAreContiguous();
    }

    [Fact]
    public void PlaceInRoster_TakesTheLowestFreeSlot()
    {
        Seed("A", "B", "C");
        var ids = ShortlistRepository.List(_db, Franchise, TierId, "S26").ToDictionary(e => e.PlayerName, e => e.EntryId);

        Assert.Equal(1, ShortlistRepository.PlaceInRoster(_db, ids["A"], slotCount: 4));
        Assert.Equal(2, ShortlistRepository.PlaceInRoster(_db, ids["B"], slotCount: 4));

        var after = ShortlistRepository.List(_db, Franchise, TierId, "S26");
        Assert.Equal(1, after.Single(e => e.PlayerName == "A").RosterSlot);
        Assert.Equal(2, after.Single(e => e.PlayerName == "B").RosterSlot);
        // C stays a candidate — nothing is placed implicitly.
        Assert.Null(after.Single(e => e.PlayerName == "C").RosterSlot);
    }

    [Fact]
    public void RemoveFromRoster_LeavesTheSlotEmptyAndKeepsThePlayerAsACandidate()
    {
        Seed("A");
        var id = ShortlistRepository.List(_db, Franchise, TierId, "S26").Single().EntryId;
        ShortlistRepository.PlaceInRoster(_db, id, slotCount: 4);

        ShortlistRepository.RemoveFromRoster(_db, id);

        var entry = ShortlistRepository.List(_db, Franchise, TierId, "S26").Single();
        Assert.Null(entry.RosterSlot);          // slot is deliberately empty again
        Assert.Equal("A", entry.PlayerName);    // still on the shortlist, not deleted
    }

    [Fact]
    public void PlaceInRoster_RefusesWhenFull_RatherThanEvictingSomeone()
    {
        // An empty slot is a deliberate statement, so filling the roster must never silently
        // bump an existing pick to make room.
        Seed("A", "B", "C", "D", "E");
        var ids = ShortlistRepository.List(_db, Franchise, TierId, "S26").ToDictionary(e => e.PlayerName, e => e.EntryId);
        foreach (var n in new[] { "A", "B", "C", "D" })
            Assert.NotNull(ShortlistRepository.PlaceInRoster(_db, ids[n], slotCount: 4));

        Assert.Null(ShortlistRepository.PlaceInRoster(_db, ids["E"], slotCount: 4));

        var after = ShortlistRepository.List(_db, Franchise, TierId, "S26");
        Assert.Equal(4, after.Count(e => e.RosterSlot is not null));
        Assert.Null(after.Single(e => e.PlayerName == "E").RosterSlot);
    }

    [Fact]
    public void PlaceInRoster_RefusesAnOccupiedSlot()
    {
        Seed("A", "B");
        var ids = ShortlistRepository.List(_db, Franchise, TierId, "S26").ToDictionary(e => e.PlayerName, e => e.EntryId);
        ShortlistRepository.PlaceInRoster(_db, ids["A"], slotCount: 4, slot: 2);

        Assert.Null(ShortlistRepository.PlaceInRoster(_db, ids["B"], slotCount: 4, slot: 2));
        // Slot 2 is taken, so the lowest free slot is 1 — not 3.
        Assert.Equal(1, ShortlistRepository.PlaceInRoster(_db, ids["B"], slotCount: 4));
    }

    [Fact]
    public void RosterPlacement_SurvivesReorderingTheShortlist()
    {
        // Rank orders the shortlist; roster placement is independent of it.
        Seed("A", "B", "C");
        var ids = ShortlistRepository.List(_db, Franchise, TierId, "S26").ToDictionary(e => e.PlayerName, e => e.EntryId);
        ShortlistRepository.PlaceInRoster(_db, ids["A"], slotCount: 4);

        ShortlistRepository.Reorder(_db, ids["C"], newRank: 1);

        var after = ShortlistRepository.List(_db, Franchise, TierId, "S26");
        Assert.Equal(1, after.Single(e => e.PlayerName == "A").RosterSlot);
        Assert.Equal("C", after.First().PlayerName);
        AssertRanksAreContiguous();
    }

    [Fact]
    public void Notes_PersistPerEntry()
    {
        Seed("flash.");
        var id = ShortlistRepository.List(_db, Franchise, TierId, "S26").Single().EntryId;

        ShortlistRepository.SetNotes(_db, id, "wants a 1st-round keeper spot");

        Assert.Equal("wants a 1st-round keeper spot",
            ShortlistRepository.List(_db, Franchise, TierId, "S26").Single().Notes);
    }

    [Fact]
    public void Shortlists_AreScopedPerTeam()
    {
        Seed("Premier guy");
        ShortlistRepository.Add(_db, Franchise, tierId: 2, rscId: null, playerName: "Master guy");
        ShortlistRepository.Add(_db, "Some Other Franchise", TierId, rscId: null, playerName: "Rival GM's guy");

        Assert.Equal(["Premier guy"], Order());
        Assert.Equal(["Master guy"],
            ShortlistRepository.List(_db, Franchise, 2, "S26").Select(e => e.PlayerName));
    }

    private void AssertRanksAreContiguous()
    {
        var ranks = _db.Query<int>(
            "SELECT rank FROM shortlist_entries WHERE franchise_name = @Franchise AND tier_id = @TierId ORDER BY rank;",
            new { Franchise, TierId }).ToList();
        Assert.Equal(Enumerable.Range(1, ranks.Count), ranks);
    }
}
