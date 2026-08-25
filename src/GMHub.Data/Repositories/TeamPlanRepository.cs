using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

/// <summary>
/// The GM's free-text plan for one team — what they're trying to do with that tier this
/// preseason. App-local, never synced.
/// </summary>
public static class TeamPlanRepository
{
    public static string? Get(SqliteConnection connection, string franchiseName, int tierId)
        => connection.QuerySingleOrDefault<string?>(
            "SELECT notes FROM team_plan_notes WHERE franchise_name = @franchiseName AND tier_id = @tierId;",
            new { franchiseName, tierId });

    public static void Set(SqliteConnection connection, string franchiseName, int tierId, string? notes)
        => connection.Execute(
            """
            INSERT INTO team_plan_notes (franchise_name, tier_id, notes, updated_at)
            VALUES (@franchiseName, @tierId, @notes, @updatedAt)
            ON CONFLICT(franchise_name, tier_id) DO UPDATE SET
                notes = excluded.notes, updated_at = excluded.updated_at;
            """,
            new { franchiseName, tierId, notes, updatedAt = DateTime.UtcNow.ToString("O") });
}
