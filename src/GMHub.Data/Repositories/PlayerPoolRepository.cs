using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed record PoolRow(
    string RscId, string PlayerName, string? FranchiseName, string? TeamName, int? TierId,
    double? BaseMmr, double? CurrentMmr, string? ContractStatus, int? ContractLength, bool IsCaptain);

public sealed record TierMakerRow(
    string RscId, string PlayerName, double? BaseMmr, double? EffectiveMmr, int? TierId,
    int? KeeperRound, int? CountRound);

public static class PlayerPoolRepository
{
    /// <summary>
    /// Overlays Tier Maker data onto the pool: keeper round and effective MMR, plus the
    /// tier assignment it considers authoritative. Players the Tier Maker knows about but
    /// Contracts doesn't (unsigned, awaiting placement) are inserted so they're searchable.
    ///
    /// <paramref name="mmrIsCurrent"/> says the rows come from a Tier Maker that describes the
    /// tiering in force — the off-season case, once the new numbers are out. Then its
    /// effective MMR also becomes the MMR every screen shows and does cap maths with
    /// (current_mmr), because the Contracts sheet is still carrying last season's figure.
    /// Left false for the Count/Keeper fallback, which holds the PREVIOUS tiering and must
    /// not overwrite the live Contracts number.
    /// </summary>
    public static void ApplyTierMaker(
        SqliteConnection connection, SqliteTransaction transaction, IEnumerable<TierMakerRow> rows,
        string syncedAt, bool mmrIsCurrent = false)
    {
        connection.Execute(
            """
            INSERT INTO player_pool
                (rsc_id, player_name, tier_id, base_mmr, effective_mmr, current_mmr, keeper_round,
                 count_round, is_captain, synced_at)
            VALUES (@RscId, @PlayerName, @TierId, @BaseMmr, @EffectiveMmr,
                    CASE WHEN @mmrIsCurrent = 1 THEN @EffectiveMmr END, @KeeperRound,
                    @CountRound, 0, @syncedAt)
            ON CONFLICT(rsc_id) DO UPDATE SET
                keeper_round  = excluded.keeper_round,
                count_round   = excluded.count_round,
                effective_mmr = excluded.effective_mmr,
                -- A blank cell in the Tier Maker keeps the Contracts figure rather than
                -- blanking a player's MMR.
                current_mmr   = CASE WHEN @mmrIsCurrent = 1
                                     THEN COALESCE(excluded.effective_mmr, player_pool.current_mmr)
                                     ELSE player_pool.current_mmr END,
                tier_id       = COALESCE(excluded.tier_id, player_pool.tier_id),
                base_mmr      = COALESCE(excluded.base_mmr, player_pool.base_mmr),
                synced_at     = excluded.synced_at;
            """,
            rows.Select(r => new
            {
                r.RscId, r.PlayerName, r.TierId, r.BaseMmr, r.EffectiveMmr, r.KeeperRound,
                r.CountRound, syncedAt, mmrIsCurrent = mmrIsCurrent ? 1 : 0
            }),
            transaction);
    }

    /// <summary>
    /// Stamps Discord IDs onto players already in the pool. Deliberately an UPDATE rather
    /// than an upsert: the member registry holds every player who has ever signed, and
    /// inserting all ~15,000 would flood search with people who aren't in the league now.
    /// </summary>
    /// <returns>How many pool players got an ID, for reporting coverage.</returns>
    public static int ApplyDiscordIds(
        SqliteConnection connection, SqliteTransaction transaction,
        IEnumerable<(string RscId, string DiscordId)> rows)
        => connection.Execute(
            """
            UPDATE player_pool SET discord_id = @DiscordId
            WHERE rsc_id = @RscId AND (discord_id IS NULL OR discord_id <> @DiscordId);
            """,
            rows.Select(r => new { r.RscId, r.DiscordId }),
            transaction);

    /// <summary>Full replace — players change teams between syncs, so a diff would leave
    /// stale rows claiming someone is still rostered where they aren't.</summary>
    public static void ReplaceAll(SqliteConnection connection, SqliteTransaction transaction, IEnumerable<PoolRow> players, string syncedAt)
    {
        connection.Execute("DELETE FROM player_pool;", transaction: transaction);

        connection.Execute(
            """
            INSERT INTO player_pool
                (rsc_id, player_name, franchise_name, team_name, tier_id, base_mmr, current_mmr,
                 contract_status, contract_length, is_captain, synced_at)
            VALUES (@RscId, @PlayerName, @FranchiseName, @TeamName, @TierId, @BaseMmr, @CurrentMmr,
                    @ContractStatus, @ContractLength, @IsCaptain, @syncedAt);
            """,
            players.Select(p => new
            {
                p.RscId, p.PlayerName, p.FranchiseName, p.TeamName, p.TierId,
                p.BaseMmr, p.CurrentMmr, p.ContractStatus, p.ContractLength, p.IsCaptain,
                syncedAt
            }),
            transaction);
    }
}
