using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

public class PlayerProfileRepositoryTests : IDisposable
{
    private const string Me = "RSC002231";
    private const int Rival = 5;

    private readonly string _dbPath;
    private readonly SqliteConnection _db;

    public PlayerProfileRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gmhub_pp_{Guid.NewGuid():N}.db");
        DbInitializer.Initialize($"Data Source={_dbPath}");
        _db = new SqliteConnection($"Data Source={_dbPath}");
        _db.Open();

        _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, franchise_name, tier_id, current_mmr,
                                     keeper_round, contract_status, synced_at)
            VALUES (@Me, 'Andrew', 'Tyrants of the Sea', @Rival, 1430, 1, 'Rostered', '');
            """, new { Me, Rival });
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private void Season(string season, int num, int gp, double scorePg,
        double? winPct = null, int? di = null, int? dt = null, string rscId = Me, int tier = Rival)
        => _db.Execute(
            """
            INSERT INTO player_stats
                (rsc_id, season, season_num, tier_id, player_name, games_played, win_pct,
                 score_pg, goals_pg, assists_pg, saves_pg, shots_pg, shooting_pct,
                 demos_inflicted, demos_taken, synced_at)
            VALUES (@rscId, @season, @num, @tier, 'x', @gp, @winPct,
                    @scorePg, 1.0, 0.5, 1.5, 2.5, 0.3, @di, @dt, '');
            """,
            new { rscId, season, num, tier, gp, winPct, scorePg, di, dt });

    [Fact]
    public void WithEnoughSeasons_TheTypicalFigureIsAMedian_AndSaysSo()
    {
        // Median, not mean: one freak season shouldn't drag a career figure with it.
        Season("S26", 26, 40, 400);
        Season("S25", 25, 40, 300);
        Season("S24", 24, 40, 200);
        Season("S23", 23, 40, 1000);   // the outlier

        var score = Assert.Single(
            PlayerProfileRepository.Load(_db, Me)!.Typical.Where(t => t.Key == "score"));

        Assert.Equal("median of 4 seasons", score.Basis);
        Assert.Equal(350, score.Value);   // (300 + 400) / 2, untouched by the 1000
    }

    [Fact]
    public void WithTwoSeasons_ItAveragesInstead_BecauseAMedianOfTwoIsJustTheMean()
    {
        Season("S26", 26, 40, 400);
        Season("S25", 25, 40, 300);

        var score = PlayerProfileRepository.Load(_db, Me)!.Typical.Single(t => t.Key == "score");

        Assert.Equal("average of 2 seasons", score.Basis);
        Assert.Equal(350, score.Value);
    }

    [Fact]
    public void WithOneSeason_TheBasisNamesThatSeason_RatherThanImplyingACareer()
    {
        Season("S26", 26, 40, 407.17);

        var score = PlayerProfileRepository.Load(_db, Me)!.Typical.Single(t => t.Key == "score");

        Assert.Equal("S26 only", score.Basis);
        Assert.Equal(407.17, score.Value!.Value, 2);
    }

    [Fact]
    public void ThinSeasonsAreLeftOutOfTheTypicalFigure()
    {
        // A three-game season would swing a career average far more than it informs it.
        Season("S26", 26, 40, 400);
        Season("S25", 25, 40, 300);
        Season("S7", 7, 3, 1200);

        var score = PlayerProfileRepository.Load(_db, Me)!.Typical.Single(t => t.Key == "score");

        Assert.Equal("average of 2 seasons", score.Basis);
        Assert.Equal(350, score.Value);
    }

    [Fact]
    public void APlayerWithOnlyThinSeasonsStillGetsAFigure()
    {
        // Excluding every season would leave the profile blank, which is worse than a
        // caveated number.
        Season("S7", 7, 3, 1200);

        var score = PlayerProfileRepository.Load(_db, Me)!.Typical.Single(t => t.Key == "score");

        Assert.Equal(1200, score.Value);
        Assert.Equal("S7 only", score.Basis);
    }

    [Fact]
    public void DemosArePerGame_DerivedFromTheSeasonTotal()
    {
        // The sheets give demo totals only, so a per-game figure has to be worked out.
        Season("S26", 26, 40, 400, di: 80, dt: 20);

        var typical = PlayerProfileRepository.Load(_db, Me)!.Typical;
        Assert.Equal(2.0, typical.Single(t => t.Key == "demos_inflicted").Value);
        Assert.Equal(0.5, typical.Single(t => t.Key == "demos_taken").Value);
    }

    [Fact]
    public void DemosTakenIsMarkedAsLowerIsBetter()
    {
        // Without this the UI would colour a rarely-demoed player as weak.
        Season("S26", 26, 40, 400, di: 80, dt: 20);

        var typical = PlayerProfileRepository.Load(_db, Me)!.Typical;
        Assert.True(typical.Single(t => t.Key == "demos_taken").LowerIsBetter);
        Assert.False(typical.Single(t => t.Key == "demos_inflicted").LowerIsBetter);
    }

    [Fact]
    public void MissingDataGivesNoFigureRatherThanZero()
    {
        // Demos exist on one sheet family only. Reporting 0 would read as "never demos
        // anyone", which is a different claim from "we don't know".
        Season("S26", 26, 40, 400);

        var demos = PlayerProfileRepository.Load(_db, Me)!.Typical.Single(t => t.Key == "demos_inflicted");
        Assert.Null(demos.Value);
        Assert.Equal("no data", demos.Basis);
    }

    // ---- radar percentiles ----

    [Fact]
    public void PercentilesRankAgainstSameSeasonSameTierPeers()
    {
        Season("S26", 26, 40, 400);
        for (var i = 0; i < 9; i++)
            Season("S26", 26, 40, 100 + i * 10, rscId: $"RSC9000{i}");

        var profile = PlayerProfileRepository.Load(_db, Me)!;
        var score = profile.Radar.Single(a => a.Key == "score_pg");

        Assert.Equal(10, profile.PeerCount);   // the player plus nine peers
        // Beats all nine of the players they are compared against, so 100th — their own row is
        // not in the denominator. It used to read 90, because the player was counted among the
        // people they were being ranked against, which capped the best in any tier below 100.
        Assert.Equal(100, score.Percentile);
        Assert.Equal("S26", profile.RadarSeason);
    }

    /// <summary>
    /// Players on the same value are level with each other, not each behind the others. Counting
    /// only peers strictly below put someone exactly average a few points under 50 — which the
    /// radar then contradicted by drawing them right on the median line.
    /// </summary>
    [Fact]
    public void PlayersTiedOnAValueRankAtTheMiddleOfThatGroup()
    {
        // Five players: two below, three level on 300 (one of them the player being profiled).
        Season("S26", 26, 40, 300);
        Season("S26", 26, 40, 300, rscId: "RSC92001");
        Season("S26", 26, 40, 300, rscId: "RSC92002");
        Season("S26", 26, 40, 100, rscId: "RSC92003");
        Season("S26", 26, 40, 200, rscId: "RSC92004");

        var score = PlayerProfileRepository.Load(_db, Me)!.Radar.Single(a => a.Key == "score_pg");

        // Of the four others: two below, two level. (2 + 2/2) / 4 = 75th.
        Assert.Equal(75, score.Percentile);
    }

    [Fact]
    public void APlayerWithNoPeersToCompareAgainstHasNoPercentile()
    {
        Season("S26", 26, 40, 400);

        var score = PlayerProfileRepository.Load(_db, Me)!.Radar.Single(a => a.Key == "score_pg");

        // Ranking someone against only themselves says nothing, so the axis is left blank
        // rather than reporting a confident 0 or 100.
        Assert.Null(score.Percentile);
    }

    [Fact]
    public void PeersWithTooFewGamesAreExcluded()
    {
        // Two games and a lucky shot would otherwise top every shooting-percentage ranking.
        Season("S26", 26, 40, 400);
        Season("S26", 26, 2, 9999, rscId: "RSC900099");

        var profile = PlayerProfileRepository.Load(_db, Me)!;

        Assert.Equal(1, profile.PeerCount);
        Assert.Equal(PlayerProfileRepository.MinGamesForPeers, profile.MinGamesForPeers);
    }

    [Fact]
    public void ForDemosTakenAHighPercentileMeansRarelyDemoed()
    {
        // The raw distribution puts a rarely-demoed player at the BOTTOM, so the percentile
        // is flipped — otherwise the radar would show his best trait as his worst.
        Season("S26", 26, 40, 400, di: 40, dt: 4);        // 0.1 taken per game — excellent
        for (var i = 0; i < 9; i++)
            Season("S26", 26, 40, 400, di: 40, dt: 40 + i, rscId: $"RSC9100{i}");

        var taken = PlayerProfileRepository.Load(_db, Me)!.Radar.Single(a => a.Key == "demos_taken_pg");

        Assert.True(taken.LowerIsBetter);
        Assert.Equal(100, taken.Percentile);
    }

    [Fact]
    public void TheRadarUsesTheMostRecentSeasonThatHasRates()
    {
        // An older season with real rates beats a newer row that has none.
        Season("S26", 26, 40, 400);
        _db.Execute(
            """
            INSERT INTO player_stats (rsc_id, season, season_num, tier_id, games_played, synced_at)
            VALUES (@Me, 'S27', 27, @Rival, 12, '');
            """, new { Me, Rival });

        Assert.Equal("S26", PlayerProfileRepository.Load(_db, Me)!.RadarSeason);
    }

    [Fact]
    public void AllEightAxesAreAlwaysReturned_EvenWhenSomeHaveNoData()
    {
        // A radar that silently drops axes changes shape between players and can't be compared.
        Season("S26", 26, 40, 400);

        var radar = PlayerProfileRepository.Load(_db, Me)!.Radar;
        Assert.Equal(PlayerProfileRepository.RadarAxes.Length, radar.Count);
        Assert.Contains(radar, a => a.Value is null);   // demos, absent from this sheet family
    }

    [Fact]
    public void AnUnknownPlayerIsNullRatherThanAnEmptyProfile()
        => Assert.Null(PlayerProfileRepository.Load(_db, "RSC000000"));

    [Fact]
    public void TheListCarriesSeasonCountAndShortlistFlag()
    {
        Season("S26", 26, 40, 400);
        Season("S25", 25, 40, 300);
        ShortlistRepository.Add(_db, "Tyrants of the Sea", Rival, Me, "Andrew");

        var row = PlayerProfileRepository.List(_db, "Tyrants of the Sea").Single(p => p.RscId == Me);

        Assert.Equal(2, row.Seasons);
        Assert.Equal(1, row.OnShortlist);
        Assert.Equal("Rostered", row.ContractStatus);
    }
}
