using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed record StatRow(
    string RscId, string? PlayerName, int TierId, string? Team,
    int? GamesPlayed, int? Wins, int? Losses, double? WinPct, int? Mvps,
    double? Score, double? Goals, double? Assists, double? Saves, double? Shots, double? ShootingPct,
    double? ScorePg, double? GoalsPg, double? AssistsPg, double? SavesPg, double? ShotsPg,
    int? Cycles, int? HatTricks, int? Playmakers, int? Saviors,
    int? DemosInflicted, int? DemosTaken);

public static class PlayerStatsRepository
{
    /// <summary>Replaces one season's stats. Keyed by season so 21 of them coexist.</summary>
    public static void ReplaceForSeason(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<StatRow> rows, string syncedAt)
    {
        connection.Execute("DELETE FROM player_stats WHERE season = @season;", new { season }, transaction);

        var seasonNum = SbvRepository.SeasonNumber(season);

        connection.Execute(
            """
            INSERT INTO player_stats
                (rsc_id, season, season_num, tier_id, player_name, team,
                 games_played, wins, losses, win_pct, mvps,
                 score, goals, assists, saves, shots, shooting_pct,
                 score_pg, goals_pg, assists_pg, saves_pg, shots_pg,
                 cycles, hat_tricks, playmakers, saviors,
                 demos_inflicted, demos_taken, synced_at)
            VALUES
                (@RscId, @season, @seasonNum, @TierId, @PlayerName, @Team,
                 @GamesPlayed, @Wins, @Losses, @WinPct, @Mvps,
                 @Score, @Goals, @Assists, @Saves, @Shots, @ShootingPct,
                 @ScorePg, @GoalsPg, @AssistsPg, @SavesPg, @ShotsPg,
                 @Cycles, @HatTricks, @Playmakers, @Saviors,
                 @DemosInflicted, @DemosTaken, @syncedAt);
            """,
            rows.Select(r => new
            {
                r.RscId, season, seasonNum, r.TierId, r.PlayerName, r.Team,
                r.GamesPlayed, r.Wins, r.Losses, r.WinPct, r.Mvps,
                r.Score, r.Goals, r.Assists, r.Saves, r.Shots, r.ShootingPct,
                r.ScorePg, r.GoalsPg, r.AssistsPg, r.SavesPg, r.ShotsPg,
                r.Cycles, r.HatTricks, r.Playmakers, r.Saviors,
                r.DemosInflicted, r.DemosTaken, syncedAt
            }),
            transaction);
    }

    /// <summary>
    /// Layers demos and the accolade counts onto a season already loaded from its SPV sheet.
    ///
    /// These columns exist ONLY on the RPV sheets, which are a separate family from the season
    /// sheets that supply everything else — so this updates rather than inserts. A player the
    /// RPV sheet knows but the season sheet does not is skipped rather than half-created: a row
    /// carrying demos and nothing else would look like a real season with every rate missing.
    ///
    /// Matched on tier as well as player and season, because someone who moved tiers mid-season
    /// has two rows and the demos belong to the tier they were earned in.
    /// </summary>
    /// <returns>How many rows were updated, so a season that matches nothing is noticed.</returns>
    public static int ApplyExtras(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<StatRow> rows)
        => connection.Execute(
            """
            UPDATE player_stats SET
                demos_inflicted = COALESCE(@DemosInflicted, demos_inflicted),
                demos_taken     = COALESCE(@DemosTaken, demos_taken),
                cycles          = COALESCE(@Cycles, cycles),
                hat_tricks      = COALESCE(@HatTricks, hat_tricks),
                playmakers      = COALESCE(@Playmakers, playmakers),
                saviors         = COALESCE(@Saviors, saviors)
            WHERE rsc_id = @RscId AND season = @season AND tier_id = @TierId;
            """,
            rows.Select(r => new
            {
                r.RscId, season, r.TierId,
                r.DemosInflicted, r.DemosTaken, r.Cycles, r.HatTricks, r.Playmakers, r.Saviors
            }),
            transaction);

    /// <summary>Seasons that already carry the RPV-only columns, so a sync can skip them.</summary>
    public static IReadOnlyList<string> SeasonsWithExtras(SqliteConnection connection)
        => connection.Query<string>(
            """
            SELECT season FROM player_stats
            GROUP BY season
            HAVING SUM(cycles IS NOT NULL) > 0 OR SUM(demos_inflicted IS NOT NULL) > 0
            ORDER BY MAX(season_num) DESC;
            """).ToList();

    /// <summary>
    /// Sets IDR and RPV on stat lines that already exist. A rating for a player with no stat
    /// line in that tier is dropped: there is no season of theirs to attach it to.
    /// </summary>
    /// <returns>How many stat lines were given a rating.</returns>
    public static int ApplyRatings(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<(string RscId, int TierId, double? Idr, double? Rpv, double? Sbv)> ratings)
        => connection.Execute(
            """
            UPDATE player_stats SET idr = @Idr, rpv = @Rpv, sbv = COALESCE(@Sbv, sbv)
            WHERE rsc_id = @RscId AND season = @season AND tier_id = @TierId;
            """,
            ratings.Select(r => new { r.RscId, season, r.TierId, r.Idr, r.Rpv, r.Sbv }),
            transaction);

    /// <summary>Seasons that already carry IDR or RPV, so a sync can skip them.</summary>
    public static IReadOnlyList<string> SeasonsWithRatings(SqliteConnection connection)
        => connection.Query<string>(
            """
            SELECT season FROM player_stats
            GROUP BY season
            HAVING SUM(idr IS NOT NULL) > 0 OR SUM(rpv IS NOT NULL) > 0 OR SUM(sbv IS NOT NULL) > 0
            ORDER BY MAX(season_num) DESC;
            """).ToList();

    /// <summary>
    /// Records what players' MMR was in a season, replacing what was held for that season.
    /// </summary>
    /// <returns>How many players were given a figure.</returns>
    public static int ApplySeasonMmr(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<(string RscId, double Mmr)> rows, string syncedAt)
        => connection.Execute(
            """
            INSERT INTO player_season_mmr (rsc_id, season, mmr, synced_at)
            VALUES (@RscId, @season, @Mmr, @syncedAt)
            ON CONFLICT(rsc_id, season) DO UPDATE SET mmr = excluded.mmr, synced_at = excluded.synced_at;
            """,
            rows.Select(r => new { r.RscId, season, r.Mmr, syncedAt }),
            transaction);

    /// <summary>Seasons whose MMR has been read, so a sync can skip the finished ones.</summary>
    public static IReadOnlyList<string> SeasonsWithMmr(SqliteConnection connection)
        => connection.Query<string>("SELECT DISTINCT season FROM player_season_mmr;").ToList();

    public static void DeleteSeason(SqliteConnection connection, string season)
        => connection.Execute("DELETE FROM player_stats WHERE season = @season;", new { season });

    /// <summary>Seasons already stored, so a sync can skip re-reading finished ones.</summary>
    public static IReadOnlyList<string> LoadedSeasons(SqliteConnection connection)
        => connection.Query<string>(
            "SELECT DISTINCT season FROM player_stats ORDER BY season_num DESC;").ToList();

    /// <summary>
    /// A cheap fingerprint of one season's stats: row count plus total games and total score.
    /// </summary>
    /// <remarks>
    /// A preseason sheet is often a copy of the finished season before it, carrying last
    /// season's numbers under this season's name — the S27 sheet was byte-identical to S26
    /// across all 1,045 rows. Storing both would double-weight those numbers in a median and
    /// flatten every career trend into a straight line, so a duplicate is detected and
    /// reported rather than kept.
    /// </remarks>
    public static string Fingerprint(IEnumerable<StatRow> rows)
    {
        var list = rows as ICollection<StatRow> ?? rows.ToList();
        var gp = list.Sum(r => r.GamesPlayed ?? 0);
        var score = list.Sum(r => r.Score ?? 0);
        return $"{list.Count}:{gp}:{score:F0}";
    }

    /// <summary>The same fingerprint for a season already in the database.</summary>
    public static IReadOnlyDictionary<string, string> StoredFingerprints(SqliteConnection connection)
        => connection.Query<SeasonFingerprint>(
            """
            SELECT season AS Season, COUNT(*) AS Rows,
                   COALESCE(SUM(games_played), 0) AS Gp,
                   -- CAST because SQLite returns an Int64 SUM when every value happens to be
                   -- a whole number, which Dapper won't widen into a double property.
                   CAST(COALESCE(SUM(score), 0) AS REAL) AS Score
            FROM player_stats GROUP BY season;
            """)
            .ToDictionary(r => r.Season, r => $"{r.Rows}:{r.Gp}:{r.Score:F0}");

    /// <summary>Settable properties, not a positional tuple: SQLite hands back Int64 for the
    /// counts and either Int64 or Double for a SUM, which strict tuple mapping rejects.</summary>
    private sealed class SeasonFingerprint
    {
        public string Season { get; set; } = string.Empty;
        public long Rows { get; set; }
        public long Gp { get; set; }
        public double Score { get; set; }
    }
}
