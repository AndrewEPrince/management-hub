using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public static class RosterEntryRepository
{
    /// <summary>Replaces every roster_entries row for this team+season in one go — simplest
    /// way to avoid stale entries (a cut/traded-away player) surviving a resync.</summary>
    public static void ReplaceForTeamAndSeason(
        SqliteConnection connection, SqliteTransaction transaction,
        int teamId, string season,
        IEnumerable<(int PlayerId, double? Mmr, int? KeeperRound, int? PriorTierId, double? Sbv, bool IsWatchlist)> entries,
        string syncedAt)
    {
        connection.Execute(
            "DELETE FROM roster_entries WHERE team_id = @teamId AND season = @season;",
            new { teamId, season }, transaction);

        connection.Execute(
            """
            INSERT INTO roster_entries (team_id, player_id, season, mmr, keeper_round, prior_tier_id, sbv, is_watchlist, synced_at)
            VALUES (@teamId, @playerId, @season, @mmr, @keeperRound, @priorTierId, @sbv, @isWatchlist, @syncedAt);
            """,
            entries.Select(e => new
            {
                teamId,
                playerId = e.PlayerId,
                season,
                mmr = e.Mmr,
                keeperRound = e.KeeperRound,
                priorTierId = e.PriorTierId,
                sbv = e.Sbv,
                isWatchlist = e.IsWatchlist,
                syncedAt
            }),
            transaction);
    }
}
