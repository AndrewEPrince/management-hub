using Dapper;
using GMHub.Core.Domain;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public static class TeamRepository
{
    public static int Upsert(SqliteConnection connection, SqliteTransaction transaction, int franchiseId, Tier tier, string? name)
    {
        return connection.QuerySingle<int>(
            """
            INSERT INTO teams (franchise_id, tier_id, name) VALUES (@franchiseId, @tierId, @name)
            ON CONFLICT(franchise_id, tier_id) DO UPDATE SET name = excluded.name
            RETURNING team_id;
            """,
            new { franchiseId, tierId = (int)tier, name },
            transaction);
    }

    public static void ReplaceCap(SqliteConnection connection, SqliteTransaction transaction, int teamId, string season, double cap, double remainingMmr, string syncedAt)
    {
        connection.Execute(
            """
            INSERT INTO team_caps (team_id, season, cap, remaining_mmr, synced_at) VALUES (@teamId, @season, @cap, @remainingMmr, @syncedAt)
            ON CONFLICT(team_id, season) DO UPDATE SET cap = excluded.cap, remaining_mmr = excluded.remaining_mmr, synced_at = excluded.synced_at;
            """,
            new { teamId, season, cap, remainingMmr, syncedAt },
            transaction);
    }
}
