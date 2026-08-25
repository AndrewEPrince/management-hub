using Dapper;
using GMHub.Core.Domain;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed class InventoryPick
{
    public long PickId { get; set; }
    public long TierId { get; set; }
    public string Tier { get; set; } = string.Empty;
    public long TierRank { get; set; }
    public long Round { get; set; }
    public long? OverallNumber { get; set; }
    public long? WithinRoundPosition { get; set; }
    public long IsFuture { get; set; }
    /// <summary>Non-null when the pick is already committed to keeping this player — it can
    /// still be traded, but doing so gives up the keeper.</summary>
    public string? KeeperNote { get; set; }
    public string? OriginFranchise { get; set; }
    /// <summary>The GM who originally owned the pick — future picks are named by GM, not franchise.</summary>
    public string? OriginGm { get; set; }
    public long? TeamCount { get; set; }

    /// <summary>Filled in by the caller from the league's own value curve.</summary>
    public double Value { get; set; }

    /// <summary>
    /// True when this pick is free AND the franchise on the other side of the trade has a
    /// keeper needing that same tier and round. Those are the picks worth something beyond
    /// their curve value — the ones to ask for, or to charge a premium for.
    /// </summary>
    public bool NeededByOtherSide { get; set; }

    public bool IsFree => string.IsNullOrWhiteSpace(KeeperNote);
}

/// <summary>A player either side could put in a trade, with the team they'd land on.</summary>
public sealed class TradePlayer
{
    public string? RscId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    /// <summary>What the trade message pings. Null when the registry doesn't list them.</summary>
    public string? DiscordId { get; set; }
    public long? TierId { get; set; }
    public string? Tier { get; set; }
    public double? CurrentMmr { get; set; }
    /// <summary>Non-null when this player is a keeper — trading them costs the other side
    /// a pick in this round to keep them.</summary>
    public long? KeeperRound { get; set; }
    /// <summary>Who holds them now. The other side of the trade is who receives them.</summary>
    public string? FranchiseName { get; set; }
    /// <summary>The receiving franchise's team in this player's tier — what the trade text
    /// prints after "to". Null if that franchise fields no team in the tier.</summary>
    public string? DestinationTeam { get; set; }
}

public sealed record TradeSides(
    string FranchiseA, string? GmA, IReadOnlyList<InventoryPick> PicksA,
    string FranchiseB, string? GmB, IReadOnlyList<InventoryPick> PicksB);

public static class TradeInventoryRepository
{
    /// <summary>
    /// Every pick a franchise currently owns, current-season and futures, with the tier's
    /// team count so each pick's value can be computed the way the league's own calculator
    /// does it.
    /// </summary>
    public static IReadOnlyList<InventoryPick> ForFranchise(
        SqliteConnection connection, string franchiseName, string season)
    {
        var picks = connection.Query<InventoryPick>(
            """
            SELECT dp.pick_id AS PickId, dp.tier_id AS TierId, t.name AS Tier, t.rank_order AS TierRank,
                   dp.round AS Round, dp.overall_number AS OverallNumber,
                   dp.within_round_position AS WithinRoundPosition,
                   dp.is_future AS IsFuture, dp.keeper_note AS KeeperNote,
                   fo.franchise_name AS OriginFranchise, fo.gm_display_name AS OriginGm,
                   td.team_count AS TeamCount
            FROM draft_picks dp
            JOIN franchises f ON f.franchise_id = dp.owning_franchise_id
            JOIN tiers t ON t.tier_id = dp.tier_id
            LEFT JOIN franchises fo ON fo.franchise_id = dp.origin_franchise_id
            LEFT JOIN tier_defs td ON td.tier_id = dp.tier_id
            WHERE f.franchise_name = @franchiseName AND dp.season = @season
            ORDER BY dp.is_future, t.rank_order, dp.round, dp.overall_number;
            """,
            new { franchiseName, season }).ToList();

        foreach (var p in picks)
        {
            var teams = (int)(p.TeamCount ?? 0);
            if (p.IsFuture != 0)
            {
                // Futures have no slot yet, so they're valued at the league's "Standard"
                // assumption — and only for rounds 1-5, as the league's calculator does.
                p.Value = p.Round is >= 1 and <= PickValuation.MaxFutureRound
                    ? PickValuation.FuturePickValue((int)p.Round, FutureValuationMode.Standard, teams)
                    : 0;
            }
            else
            {
                // The sheet's Pck/Rd column is authoritative for position within the round.
                var position = (int)(p.WithinRoundPosition ?? p.OverallNumber ?? 1);
                p.Value = PickValuation.BaseValueByRound.ContainsKey((int)p.Round)
                    ? PickValuation.PickValue((int)p.Round, position, teams > 0 ? teams : 1)
                    : 0;
            }
        }

        return picks
            .OrderBy(p => p.IsFuture)
            .ThenBy(p => p.TierRank)
            .ThenBy(p => p.Round)
            .ThenBy(p => p.OverallNumber ?? 0)
            .ToList();
    }


    /// <summary>
    /// Both sides of a prospective trade, with each pick flagged when the OTHER franchise has
    /// a keeper needing that tier and round. Computed from data already synced: keeper rounds
    /// come from the Tier Maker (or Count/Keeper), pick ownership from the Draft Board.
    /// </summary>
    public static TradeSides ForTrade(
        SqliteConnection connection, string franchiseA, string franchiseB, string season)
    {
        var a = ForFranchise(connection, franchiseA, season);
        var b = ForFranchise(connection, franchiseB, season);

        var needA = KeeperShortfall(connection, franchiseA);
        var needB = KeeperShortfall(connection, franchiseB);

        // A pick of A's is worth flagging to B only when B is SHORT a pick for a keeper at
        // that tier and round. Already having a keeper there isn't enough — if B holds the
        // picks it needs, one more buys nothing and the highlight would be noise.
        //
        // FUTURES ARE NEVER FLAGGED. A keeper is retained with a pick in THIS season's draft,
        // so next season's pick can't fill the gap — it arrives a season too late. Marking a
        // future as "they need this for a keeper" points at a trade that wouldn't help them.
        bool Leverage(InventoryPick p, HashSet<(int, int)> theirNeed)
            => p.IsFuture == 0 && p.IsFree && theirNeed.Contains(((int)p.TierId, (int)p.Round));

        foreach (var p in a) p.NeededByOtherSide = Leverage(p, needB);
        foreach (var p in b) p.NeededByOtherSide = Leverage(p, needA);

        return new TradeSides(
            franchiseA, Gm(connection, franchiseA), a,
            franchiseB, Gm(connection, franchiseB), b);
    }

    /// <summary>
    /// Players on either side of a trade, matched by name. Only these two franchises' players
    /// are searchable — a trade can't move someone who belongs to a third franchise, and free
    /// agents come through the draft rather than a trade.
    /// </summary>
    public static IReadOnlyList<TradePlayer> SearchTradablePlayers(
        SqliteConnection connection, string franchiseA, string franchiseB, string query, int limit = 20)
        => connection.Query<TradePlayer>(
            """
            SELECT pp.rsc_id AS RscId, pp.player_name AS PlayerName,
                   pp.discord_id AS DiscordId, pp.tier_id AS TierId,
                   t.name AS Tier, pp.current_mmr AS CurrentMmr, pp.keeper_round AS KeeperRound,
                   pp.franchise_name AS FranchiseName, dt.name AS DestinationTeam
            FROM player_pool pp
            LEFT JOIN tiers t ON t.tier_id = pp.tier_id
            -- Whichever of the two franchises isn't holding them is the one receiving them.
            LEFT JOIN franchises df
                   ON df.franchise_name = CASE WHEN pp.franchise_name = @franchiseA
                                               THEN @franchiseB ELSE @franchiseA END
            LEFT JOIN teams dt ON dt.franchise_id = df.franchise_id AND dt.tier_id = pp.tier_id
            WHERE pp.franchise_name IN (@franchiseA, @franchiseB)
              AND pp.player_name LIKE @like
            ORDER BY CASE WHEN pp.player_name LIKE @prefix THEN 0 ELSE 1 END,
                     pp.current_mmr DESC
            LIMIT @limit;
            """,
            new { franchiseA, franchiseB, like = $"%{query}%", prefix = $"{query}%", limit }).ToList();

    /// <summary>
    /// (tier, round) pairs where a franchise has MORE keepers to retain than it holds picks in
    /// that round — the rounds where it needs to trade for another pick.
    ///
    /// Existence of a keeper is not the question, sufficiency is. Four Elite round-1 keepers
    /// against one Elite round-1 pick is a franchise short three picks; two keepers against
    /// two picks is a franchise that needs nothing. Only futures are excluded from supply:
    /// keeping a player takes a pick in this season's draft.
    /// </summary>
    private static HashSet<(int Tier, int Round)> KeeperShortfall(
        SqliteConnection connection, string franchiseName)
    {
        var rows = connection.Query<KeeperNeed>(
            """
            WITH demand AS (
                SELECT tier_id, keeper_round AS round, COUNT(*) AS n FROM player_pool
                WHERE franchise_name = @franchiseName
                  AND keeper_round IS NOT NULL AND tier_id IS NOT NULL
                GROUP BY tier_id, keeper_round
            ),
            supply AS (
                SELECT dp.tier_id, dp.round, COUNT(*) AS n FROM draft_picks dp
                JOIN franchises f ON f.franchise_id = dp.owning_franchise_id
                WHERE f.franchise_name = @franchiseName AND dp.is_future = 0
                GROUP BY dp.tier_id, dp.round
            )
            SELECT d.tier_id AS TierId, d.round AS Round
            FROM demand d
            LEFT JOIN supply s ON s.tier_id = d.tier_id AND s.round = d.round
            WHERE d.n > COALESCE(s.n, 0);
            """,
            new { franchiseName });

        return rows.Select(r => ((int)r.TierId, (int)r.Round)).ToHashSet();
    }

    /// <summary>SQLite hands back Int64, so this needs settable properties, not a positional record.</summary>
    private sealed class KeeperNeed
    {
        public long TierId { get; set; }
        public long Round { get; set; }
    }

    private static string? Gm(SqliteConnection connection, string franchiseName)
        => connection.QuerySingleOrDefault<string?>(
            "SELECT gm_display_name FROM franchises WHERE franchise_name = @franchiseName;", new { franchiseName });
}
