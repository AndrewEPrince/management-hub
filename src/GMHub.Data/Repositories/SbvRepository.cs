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
}
