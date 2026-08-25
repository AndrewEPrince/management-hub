using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed record PickRow(
    int TierId, int Round, int? OverallNumber, int? WithinRoundPosition,
    int? OriginFranchiseId, int? OwningFranchiseId, bool IsFuture, string? KeeperNote);

/// <summary>One franchise's holding in a given tier+round — what the keeper question needs.</summary>
public sealed class OwnedPick
{
    public long TierId { get; set; }
    public long Round { get; set; }
    public long? OverallNumber { get; set; }
    public string? KeeperNote { get; set; }
    public long IsFuture { get; set; }
}

public static class DraftPickRepository
{
    /// <summary>Full replace for a season — picks change hands via trades, so diffing would
    /// leave stale ownership behind.</summary>
    public static void ReplaceForSeason(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<PickRow> picks, bool isFuture, string syncedAt)
    {
        connection.Execute(
            "DELETE FROM draft_picks WHERE season = @season AND is_future = @isFuture;",
            new { season, isFuture }, transaction);

        connection.Execute(
            """
            INSERT INTO draft_picks
                (season, tier_id, round, overall_number, within_round_position,
                 origin_franchise_id, owning_franchise_id, is_future, keeper_note, synced_at)
            VALUES (@season, @TierId, @Round, @OverallNumber, @WithinRoundPosition,
                    @OriginFranchiseId, @OwningFranchiseId, @IsFuture, @KeeperNote, @syncedAt);
            """,
            picks.Select(p => new
            {
                season, p.TierId, p.Round, p.OverallNumber, p.WithinRoundPosition,
                p.OriginFranchiseId, p.OwningFranchiseId, p.IsFuture, p.KeeperNote, syncedAt
            }),
            transaction);
    }

    /// <summary>
    /// The picks a franchise holds in one tier, current season. Used to answer whether a
    /// keeper can actually be retained: keeping a round-N keeper requires owning a round-N pick.
    /// </summary>
    public static IReadOnlyList<OwnedPick> OwnedInTier(
        SqliteConnection connection, string franchiseName, int tierId, string season)
        => connection.Query<OwnedPick>(
            """
            SELECT dp.tier_id AS TierId, dp.round AS Round, dp.overall_number AS OverallNumber,
                   dp.keeper_note AS KeeperNote, dp.is_future AS IsFuture
            FROM draft_picks dp
            JOIN franchises f ON f.franchise_id = dp.owning_franchise_id
            WHERE f.franchise_name = @franchiseName AND dp.tier_id = @tierId
              AND dp.season = @season AND dp.is_future = 0
            ORDER BY dp.round, dp.overall_number;
            """,
            new { franchiseName, tierId, season }).ToList();
}
