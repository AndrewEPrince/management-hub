using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed record SbvRow(
    string RscId, string? PlayerName, int? PriorTierId, double? Sbv, int? GamesPlayed, double? Rpv);

public static class SbvRepository
{
    /// <summary>Replaces one season's snapshot. Keyed by season so several seasons can
    /// coexist — the UI states which season the SBV it shows came from.</summary>
    public static void ReplaceForSeason(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<SbvRow> snapshots, string syncedAt)
    {
        connection.Execute("DELETE FROM sbv_snapshots WHERE season = @season;", new { season }, transaction);

        var seasonNum = SeasonNumber(season);

        connection.Execute(
            """
            INSERT INTO sbv_snapshots
                (rsc_id, season, season_num, player_name, prior_tier_id, sbv, games_played, rpv, synced_at)
            VALUES (@RscId, @season, @seasonNum, @PlayerName, @PriorTierId, @Sbv, @GamesPlayed, @Rpv, @syncedAt);
            """,
            snapshots.Select(s => new
            {
                s.RscId, season, seasonNum, s.PlayerName, s.PriorTierId, s.Sbv, s.GamesPlayed, s.Rpv, syncedAt
            }),
            transaction);
    }

    /// <summary>"S26" -> 26. Null when the label carries no number, so it sorts last.</summary>
    public static int? SeasonNumber(string? season)
    {
        if (string.IsNullOrWhiteSpace(season)) return null;
        var digits = new string(season.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) ? n : null;
    }

    /// <summary>Seasons currently loaded, most recent first — for showing coverage in the UI.</summary>
    public static IReadOnlyList<string> LoadedSeasons(SqliteConnection connection)
        => connection.Query<string>(
            "SELECT DISTINCT season FROM sbv_snapshots ORDER BY season_num DESC;").ToList();

    public static void DeleteSeason(SqliteConnection connection, string season)
        => connection.Execute("DELETE FROM sbv_snapshots WHERE season = @season;", new { season });

    /// <summary>
    /// A signature of one season's GAMES, used to spot a preseason sheet that is really last
    /// season's numbers under this season's name.
    ///
    /// Deliberately built from games played and NOT from SBV. The S27 sheet was a copy of S26 in
    /// every row but one — a single player's SBV had been edited by hand, with his games played
    /// left untouched — so any signature including SBV would have missed the copy over one
    /// changed number. Games played is what a real season actually moves: a season nobody has
    /// played is all zeroes, and two genuinely different seasons do not land on the same row
    /// count AND the same total games across a thousand players.
    ///
    /// Computable identically from freshly-parsed rows and from what is already stored, which is
    /// what lets a new read be compared against every season already held.
    /// </summary>
    public static string GamesFingerprint(IEnumerable<SbvRow> rows)
    {
        var list = rows as ICollection<SbvRow> ?? rows.ToList();
        return $"{list.Count}/{list.Sum(r => (long)(r.GamesPlayed ?? 0))}";
    }

    /// <summary>The same signature for each season already stored.</summary>
    public static IReadOnlyDictionary<string, string> StoredGamesFingerprints(SqliteConnection connection)
        => connection.Query<StoredGames>(
                """
                SELECT season AS Season, COUNT(*) AS N, COALESCE(SUM(games_played), 0) AS Gp
                FROM sbv_snapshots GROUP BY season;
                """)
            .ToDictionary(r => r.Season, r => $"{r.N}/{r.Gp}", StringComparer.OrdinalIgnoreCase);

    private sealed class StoredGames
    {
        public string Season { get; set; } = string.Empty;
        public long N { get; set; }
        public long Gp { get; set; }
    }
}
