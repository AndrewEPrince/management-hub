using Dapper;
using GMHub.Core.Domain;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public static class TierDefRepository
{
    /// <summary>Tier band + team count, from the league's Tiers tab. Leaves any existing
    /// cap intact (that arrives separately, from the Teams tab).</summary>
    public static void UpsertDefinition(
        SqliteConnection connection, SqliteTransaction transaction,
        Tier tier, int? teamCount, double? maxMmr, double? minMmr, string syncedAt)
    {
        connection.Execute(
            """
            INSERT INTO tier_defs (tier_id, team_count, max_mmr, min_mmr, synced_at)
            VALUES (@tierId, @teamCount, @maxMmr, @minMmr, @syncedAt)
            ON CONFLICT(tier_id) DO UPDATE SET
                team_count = excluded.team_count,
                max_mmr = excluded.max_mmr,
                min_mmr = excluded.min_mmr,
                synced_at = excluded.synced_at;
            """,
            new { tierId = (int)tier, teamCount, maxMmr, minMmr, syncedAt },
            transaction);
    }

    /// <summary>Cap only, from the Teams tab — every team in a tier shares it.</summary>
    public static void UpsertCap(
        SqliteConnection connection, SqliteTransaction transaction, Tier tier, double cap, string syncedAt)
    {
        connection.Execute(
            """
            INSERT INTO tier_defs (tier_id, cap, synced_at) VALUES (@tierId, @cap, @syncedAt)
            ON CONFLICT(tier_id) DO UPDATE SET cap = excluded.cap, synced_at = excluded.synced_at;
            """,
            new { tierId = (int)tier, cap, syncedAt },
            transaction);
    }
}
