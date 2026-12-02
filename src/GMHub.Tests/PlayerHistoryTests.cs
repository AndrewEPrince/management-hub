using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// The past record shown beside the ratings, and the all-seasons line at the top of it.
/// The line is the part with judgement in it: each figure has to be averaged the way that
/// figure honestly averages, and they are not all the same way.
/// </summary>
public class PlayerHistoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteConnection _db;

    public PlayerHistoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gmhub_ph_{Guid.NewGuid():N}.db");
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

    private void Played(string season, int gp, int wins, int losses, double goalsPg, int tierId = 2) =>
        _db.Execute(
            """
            INSERT INTO player_stats (rsc_id, season, season_num, tier_id, player_name, team,
                                      games_played, wins, losses, win_pct, goals_pg, assists_pg,
                                      saves_pg, synced_at)
            VALUES ('RSC1', @season, @num, @tierId, 'Kestrel', 'Giant Squids', @gp, @wins, @losses,
                    @winPct, @goalsPg, 0.5, 1.5, 'now');
            """,
            new
            {
                season, num = int.Parse(season.TrimStart('S')), tierId, gp, wins, losses, goalsPg,
                winPct = gp == 0 ? (double?)null : (double)wins / gp
            });

    private void Sbv(string season, double sbv) =>
        _db.Execute(
            "INSERT INTO sbv_snapshots (rsc_id, season, sbv, synced_at) VALUES ('RSC1', @season, @sbv, 'now');",
            new { season, sbv });

    private IReadOnlyList<PastSeason> Seasons() => PlayerHistoryRepository.Seasons(_db, "RSC1");

    [Fact]
    public void SeasonsComeNewestFirst_EachWithItsSbv()
    {
        Played("S25", 20, 10, 10, 0.8);
        Played("S26", 30, 20, 10, 1.0);
        Sbv("S25", 1.10);
        Sbv("S26", 1.30);

        var seasons = Seasons();

        Assert.Equal(["S26", "S25"], seasons.Select(s => s.Season));
        Assert.Equal(1.30, seasons[0].Sbv);
        Assert.Equal(1.10, seasons[1].Sbv);
    }

    [Fact]
    public void ASeasonWithNoGamesIsNotPartOfTheRecord()
    {
        Played("S26", 30, 20, 10, 1.0);
        Played("S27", 0, 0, 0, 0);

        Assert.Equal("S26", Assert.Single(Seasons()).Season);
    }

    [Fact]
    public void TheAllLineTotalsGamesAndRecord()
    {
        Played("S25", 20, 10, 10, 0.8);
        Played("S26", 30, 20, 10, 1.0);

        var all = PlayerHistoryRepository.Average(Seasons())!;

        Assert.Equal(50, all.GamesPlayed);
        Assert.Equal(30, all.Wins);
        Assert.Equal(20, all.Losses);
    }

    /// <summary>A 4-game season must not count as much as a 40-game one.</summary>
    [Fact]
    public void WinRateAndPerGameFiguresAreWeightedByGames()
    {
        Played("S25", 4, 4, 0, 2.0);     // a hot four games
        Played("S26", 36, 18, 18, 1.0);

        var all = PlayerHistoryRepository.Average(Seasons())!;

        // 22 wins from 40 games, not the 75% that averaging 100% and 50% would give.
        Assert.Equal(0.55, all.WinPct!.Value, 6);
        // (2.0 × 4 + 1.0 × 36) / 40, not the 1.5 a plain mean of the two seasons gives.
        Assert.Equal(1.1, all.GoalsPg!.Value, 6);
    }

    /// <summary>SBV is a rating for a season, not a count per game, so it is the plain mean
    /// of the seasons — the same career SBV the Players tab shows.</summary>
    [Fact]
    public void SbvIsThePlainMeanOfTheSeasons()
    {
        Played("S25", 4, 4, 0, 2.0);
        Played("S26", 36, 18, 18, 1.0);
        Sbv("S25", 2.0);
        Sbv("S26", 1.0);

        Assert.Equal(1.5, PlayerHistoryRepository.Average(Seasons())!.Sbv!.Value, 6);
    }

    /// <summary>A season split across two tiers is two lines of stats but one SBV.</summary>
    [Fact]
    public void ASeasonSplitAcrossTiersCountsItsSbvOnce()
    {
        Played("S25", 20, 10, 10, 1.0);
        Played("S26", 20, 10, 10, 1.0, tierId: 2);
        Played("S26", 10, 5, 5, 1.0, tierId: 3);
        Sbv("S25", 1.0);
        Sbv("S26", 2.0);

        var seasons = Seasons();
        Assert.Equal(3, seasons.Count);
        Assert.Equal(1.5, PlayerHistoryRepository.Average(seasons)!.Sbv!.Value, 6);
    }

    [Fact]
    public void ASeasonWithoutAnSbvIsLeftOutOfTheSbvAverage_NotCountedAsZero()
    {
        Played("S25", 20, 10, 10, 1.0);
        Played("S26", 20, 10, 10, 1.0);
        Sbv("S26", 1.4);

        Assert.Equal(1.4, PlayerHistoryRepository.Average(Seasons())!.Sbv!.Value, 6);
    }

    [Fact]
    public void WithNoSeasonsThereIsNoAllLine()
    {
        Assert.Null(PlayerHistoryRepository.Average(Seasons()));
    }
}
