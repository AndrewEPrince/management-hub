using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// What the Trade tab shows on each side, and which picks it flags as leverage. These are
/// the rules the coloured chips encode, so a regression here quietly misprices trades.
/// </summary>
public class TradeSidesTests : IDisposable
{
    private const string Mine = "Tyrants of the Sea";
    private const string Theirs = "D20";
    private const string Season = "S27";
    private const int Elite = 3;

    private readonly string _dbPath;
    private readonly SqliteConnection _db;

    public TradeSidesTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gmhub_ts_{Guid.NewGuid():N}.db");
        DbInitializer.Initialize($"Data Source={_dbPath}");
        _db = new SqliteConnection($"Data Source={_dbPath}");
        _db.Open();

        _db.Execute(
            """
            INSERT INTO franchises (franchise_name, gm_display_name) VALUES (@mine, 'dyl'), (@theirs, 'ThatHomieGage');
            INSERT OR REPLACE INTO tier_defs (tier_id, team_count, synced_at) VALUES (@elite, 28, '');
            """,
            new { mine = Mine, theirs = Theirs, elite = Elite });
    }

    /// <summary>Fielding a team in a tier is what earns the guaranteed round 1-5 futures there.</summary>
    private void Team(string franchise)
        => _db.Execute(
            "INSERT INTO teams (franchise_id, tier_id, name) VALUES (@id, @tier, 'squad');",
            new { id = FranchiseId(franchise), tier = Elite });

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private long FranchiseId(string name) =>
        _db.QuerySingle<long>("SELECT franchise_id FROM franchises WHERE franchise_name = @name;", new { name });

    private void Pick(string owner, int round, int? overall, string? keeperNote = null,
        bool future = false, string? origin = null)
        => _db.Execute(
            """
            INSERT INTO draft_picks
                (season, tier_id, round, overall_number, within_round_position,
                 origin_franchise_id, owning_franchise_id, is_future, keeper_note, synced_at)
            VALUES (@season, @tier, @round, @overall, @overall, @origin, @owner, @future, @keeperNote, '');
            """,
            new
            {
                season = Season, tier = Elite, round, overall,
                origin = FranchiseId(origin ?? owner), owner = FranchiseId(owner),
                future = future ? 1 : 0, keeperNote
            });

    private void Keeper(string franchise, string rscId, int keeperRound)
        => _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, franchise_name, tier_id, keeper_round, synced_at)
            VALUES (@rscId, @rscId, @franchise, @tier, @keeperRound, '');
            """,
            new { rscId, franchise, tier = Elite, keeperRound });

    [Fact]
    public void EachSideShowsOnlyThePicksItCurrentlyOwns()
    {
        Pick(Mine, round: 1, overall: 1);
        Pick(Theirs, round: 2, overall: 30);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.Equal([1L], sides.PicksA.Select(p => p.Round));
        Assert.Equal([2L], sides.PicksB.Select(p => p.Round));
    }

    [Fact]
    public void FuturesFollowTheCurrentOwner_NotTheGmTheyCameFrom()
    {
        // The whole point of the futures line: next season's picks as they stand, so one
        // traded IN shows up here and one traded AWAY does not.
        Pick(Theirs, round: 1, overall: null, future: true, origin: Mine);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.Empty(sides.PicksA);
        var traded = Assert.Single(sides.PicksB);
        Assert.Equal(1, traded.IsFuture);
        // Still labelled with where it came from, which is what the trade text prints.
        Assert.Equal(Mine, traded.OriginFranchise);
        Assert.Equal("dyl", traded.OriginGm);
    }

    [Fact]
    public void AFreePickIsFlagged_WhenTheOtherSideIsShortAPickForAKeeperInThatRound()
    {
        Pick(Mine, round: 2, overall: 37);          // free, and they're short in round 2
        Pick(Mine, round: 3, overall: 67);          // free, but nobody is short in round 3
        Keeper(Theirs, "RSC-KEEP", keeperRound: 2); // one keeper, zero round-2 picks

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        var flagged = sides.PicksA.Single(p => p.NeededByOtherSide);
        Assert.Equal(2, flagged.Round);
        Assert.DoesNotContain(sides.PicksB, p => p.NeededByOtherSide);
    }

    [Fact]
    public void NoFlag_WhenTheOtherSideAlreadyHoldsAPickForEveryKeeperInThatRound()
    {
        // One keeper, one pick to keep him with: they need nothing more in round 2.
        Pick(Mine, round: 2, overall: 37);
        Pick(Theirs, round: 2, overall: 40);
        Keeper(Theirs, "RSC-KEEP", keeperRound: 2);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.DoesNotContain(sides.PicksA, p => p.NeededByOtherSide);
    }

    [Fact]
    public void TheFlagCountsKeepers_NotJustTheirExistence()
    {
        // Two round-2 keepers against one round-2 pick: still short one, so still flagged.
        Pick(Mine, round: 2, overall: 37);
        Pick(Theirs, round: 2, overall: 40);
        Keeper(Theirs, "RSC-A", keeperRound: 2);
        Keeper(Theirs, "RSC-B", keeperRound: 2);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.Single(sides.PicksA, p => p.NeededByOtherSide);
    }

    [Fact]
    public void AFutureIsNeverFlaggedAsKeeperLeverage_EvenWhenTheyAreShortThatRound()
    {
        // They're genuinely short a round-2 pick. Your round-2 FUTURE still can't fix it —
        // a keeper is paid for in this season's draft — so highlighting it would send you
        // into a trade that does nothing for them.
        Team(Mine);
        Pick(Mine, round: 2, overall: null, future: true, origin: Mine);
        Keeper(Theirs, "RSC-A", keeperRound: 2);
        Keeper(Theirs, "RSC-B", keeperRound: 2);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        var future = Assert.Single(sides.PicksA.Where(p => p.IsFuture == 1));
        Assert.False(future.NeededByOtherSide);
    }

    [Fact]
    public void ACurrentPickIsStillFlagged_WhileTheFutureBesideItIsNot()
    {
        // Same tier and round, one of each: only the one that can actually be spent on the
        // keeper lights up.
        Team(Mine);
        Pick(Mine, round: 2, overall: 37);
        Pick(Mine, round: 2, overall: null, future: true, origin: Mine);
        Keeper(Theirs, "RSC-KEEP", keeperRound: 2);

        var mine = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season).PicksA;

        Assert.True(mine.Single(p => p.IsFuture == 0).NeededByOtherSide);
        Assert.False(mine.Single(p => p.IsFuture == 1).NeededByOtherSide);
    }

    [Fact]
    public void FuturesDoNotCoverAKeeper_SoTheyDontCancelTheShortfall()
    {
        // A keeper is paid for with a pick in this season's draft; next season's is no help.
        Pick(Mine, round: 2, overall: 37);
        Pick(Theirs, round: 2, overall: null, future: true);
        Keeper(Theirs, "RSC-KEEP", keeperRound: 2);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.Single(sides.PicksA, p => p.NeededByOtherSide);
    }

    [Fact]
    public void AKeeperCommittedPickIsNeverFlaggedAsLeverage_ButIsStillTradeable()
    {
        // Keeper picks can be traded — they just cost you the keeper, so they're shown with
        // a warning rather than offered up as spare change.
        Pick(Mine, round: 2, overall: 37, keeperNote: "Chaddy");
        Keeper(Theirs, "RSC-KEEP", keeperRound: 2);

        var pick = Assert.Single(TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season).PicksA);

        Assert.False(pick.IsFree);
        Assert.False(pick.NeededByOtherSide);
        Assert.Equal("Chaddy", pick.KeeperNote);
    }

    [Fact]
    public void TheFlagIsAboutTheOtherSidesShortfall_NotYourOwn()
    {
        // Being short a round-2 pick yourself says nothing about whether they want yours.
        Pick(Mine, round: 2, overall: 37);
        Keeper(Mine, "RSC-OURS", keeperRound: 2);
        Keeper(Mine, "RSC-OURS2", keeperRound: 2);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.DoesNotContain(sides.PicksA, p => p.NeededByOtherSide);
    }

    // The guaranteed rounds 1-5 slate is built during sync, not here — see
    // SyncOrchestratorTests. This layer's job is to report faithfully what's stored.

    [Fact]
    public void TwoFuturesInTheSameRoundBothShow_WhenOneWasTradedIn()
    {
        // Holding your own Elite 1st and someone else's is legitimate, and the two must stay
        // separate chips rather than collapsing into one.
        Team(Mine);
        Team(Theirs);
        Pick(Mine, round: 1, overall: null, future: true, origin: Mine);
        Pick(Mine, round: 1, overall: null, future: true, origin: Theirs);

        var round1 = TradeInventoryRepository.ForFranchise(_db, Mine, Season)
            .Where(p => p.IsFuture == 1 && p.Round == 1).ToList();

        Assert.Equal(2, round1.Count);
        Assert.Equal([Theirs, Mine], round1.Select(p => p.OriginFranchise).OrderBy(n => n));
        Assert.Equal(2, round1.Select(p => p.PickId).Distinct().Count());
    }

    [Fact]
    public void AFutureTradedAwayShowsOnTheNewOwnersSideOnly()
    {
        Team(Mine);
        Pick(Theirs, round: 3, overall: null, future: true, origin: Mine);

        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.Empty(sides.PicksA.Where(p => p.IsFuture == 1));
        var gone = Assert.Single(sides.PicksB.Where(p => p.IsFuture == 1));
        Assert.Equal(3, gone.Round);
        // Still named after whoever it originally belonged to.
        Assert.Equal(Mine, gone.OriginFranchise);
    }

    [Fact]
    public void NothingStoredMeansNoFuturesShown()
    {
        Team(Mine);

        Assert.Empty(TradeInventoryRepository.ForFranchise(_db, Mine, Season).Where(p => p.IsFuture == 1));
    }

    [Fact]
    public void SidesCarryTheGmNames_SoTheTradeTextCanAddressThem()
    {
        var sides = TradeInventoryRepository.ForTrade(_db, Mine, Theirs, Season);

        Assert.Equal("dyl", sides.GmA);
        Assert.Equal("ThatHomieGage", sides.GmB);
    }
}
