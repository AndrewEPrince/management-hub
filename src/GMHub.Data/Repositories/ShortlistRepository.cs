using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

/// <summary>Settable properties rather than a positional record: Dapper maps by property
/// name and copes with SQLite widening INTEGER to Int64, which constructor matching won't.</summary>
public sealed class ShortlistEntry
{
    public long EntryId { get; set; }
    public long Rank { get; set; }

    /// <summary>0 while the entry is still in the triage queue awaiting a deliberate position.</summary>
    public long Placed { get; set; }
    public string? RscId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public double? CurrentMmr { get; set; }
    public long? TierId { get; set; }
    /// <summary>The player's CURRENT tier, from the live player pool — distinct from
    /// <see cref="PriorTier"/>, which is the tier they played in during the SBV season.</summary>
    public string? Tier { get; set; }
    public string? PriorTier { get; set; }
    public double? Sbv { get; set; }
    public string? ContractStatus { get; set; }
    public string? FranchiseName { get; set; }
    /// <summary>NULL = a shortlist candidate; 1..N = placed in that roster slot.</summary>
    public long? RosterSlot { get; set; }
    /// <summary>Retaining this player costs a pick in this draft round.</summary>
    public long? KeeperRound { get; set; }
    /// <summary>Which season <see cref="Sbv"/> and <see cref="PriorTier"/> actually came
    /// from — the most recent season this player appears in, which may be older than the
    /// newest season loaded.</summary>
    public string? SbvSeason { get; set; }
}

public static class ShortlistRepository
{
    /// <summary>
    /// One team's ranked shortlist, joined out to live pool data and the SBV snapshot.
    /// Rank order IS the plan: entries 1-4 are the planned roster.
    /// </summary>
    public static IReadOnlyList<ShortlistEntry> List(
        SqliteConnection connection, string franchiseName, int tierId, string? sbvSeason)
    {
        return connection.Query<ShortlistEntry>(
            """
            SELECT se.entry_id AS EntryId, se.rank AS Rank, se.rsc_id AS RscId,
                   se.player_name AS PlayerName, se.notes AS Notes,
                   pp.current_mmr AS CurrentMmr, pp.tier_id AS TierId,
                   ct.name AS Tier, pt.name AS PriorTier, sb.sbv AS Sbv, sb.season AS SbvSeason,
                   pp.contract_status AS ContractStatus, pp.franchise_name AS FranchiseName,
                   se.roster_slot AS RosterSlot, pp.keeper_round AS KeeperRound,
                   se.placed AS Placed
            FROM shortlist_entries se
            LEFT JOIN player_pool pp ON pp.rsc_id = se.rsc_id
            LEFT JOIN tiers ct ON ct.tier_id = pp.tier_id
            LEFT JOIN (
                SELECT rsc_id, season, prior_tier_id, sbv,
                       ROW_NUMBER() OVER (PARTITION BY rsc_id ORDER BY season_num DESC) AS rn
                FROM sbv_snapshots
                WHERE sbv IS NOT NULL OR prior_tier_id IS NOT NULL
            ) sb ON sb.rsc_id = se.rsc_id AND sb.rn = 1
            LEFT JOIN tiers pt ON pt.tier_id = sb.prior_tier_id
            WHERE se.franchise_name = @franchiseName AND se.tier_id = @tierId
            -- Unplaced entries sit below everything positioned by hand, whatever rank they
            -- happen to hold, so a triage queue can never displace the actual plan.
            ORDER BY se.placed DESC, se.rank;
            """,
            new { franchiseName, tierId, sbvSeason }).ToList();
    }

    /// <summary>
    /// Appends a player at the end of the shortlist. Returns false when they're already on
    /// it — the schema enforces this too, but checking first turns a constraint violation
    /// into a plain "already there" the UI can report calmly.
    /// </summary>
    /// <param name="placed">
    /// False adds them to the triage queue instead of the plan. Everything added from the UI
    /// arrives this way — appending to the bottom of a ranked list looks like a decision, and
    /// the whole value of the queue is being able to tell "not judged yet" from "judged last".
    /// </param>
    public static bool Add(
        SqliteConnection connection, string franchiseName, int tierId, string? rscId, string playerName,
        bool placed = true)
    {
        using var tx = connection.BeginTransaction();

        var already = connection.ExecuteScalar<int>(
            """
            SELECT COUNT(*) FROM shortlist_entries
            WHERE franchise_name = @franchiseName AND tier_id = @tierId
              AND COALESCE(rsc_id, player_name) = COALESCE(@rscId, @playerName);
            """,
            new { franchiseName, tierId, rscId, playerName }, tx);
        if (already > 0) return false;

        var nextRank = connection.ExecuteScalar<int>(
            "SELECT COALESCE(MAX(rank), 0) + 1 FROM shortlist_entries WHERE franchise_name = @franchiseName AND tier_id = @tierId;",
            new { franchiseName, tierId }, tx);

        connection.Execute(
            """
            INSERT INTO shortlist_entries (franchise_name, tier_id, rank, rsc_id, player_name, created_at, placed)
            VALUES (@franchiseName, @tierId, @nextRank, @rscId, @playerName, @createdAt, @placedFlag);
            """,
            new
            {
                franchiseName, tierId, nextRank, rscId, playerName,
                createdAt = DateTime.UtcNow.ToString("O"), placedFlag = placed ? 1 : 0
            }, tx);
        tx.Commit();
        return true;
    }

    /// <summary>
    /// Moves an entry out of the triage queue and into the plan at <paramref name="newRank"/>.
    /// One operation rather than two, because a placed-but-unranked entry would sit in neither
    /// list — visible in the plan without a position, or gone from the queue before it landed.
    /// </summary>
    public static void Place(SqliteConnection connection, long entryId, int newRank)
    {
        connection.Execute(
            "UPDATE shortlist_entries SET placed = 1 WHERE entry_id = @entryId;", new { entryId });
        Reorder(connection, entryId, newRank);
    }

    /// <summary>Sends an entry back to the queue without losing it.</summary>
    public static void Unplace(SqliteConnection connection, long entryId)
        => connection.Execute(
            "UPDATE shortlist_entries SET placed = 0 WHERE entry_id = @entryId;", new { entryId });

    public static void Remove(SqliteConnection connection, long entryId)
    {
        using var tx = connection.BeginTransaction();
        var row = connection.QuerySingleOrDefault<(string FranchiseName, int TierId, int Rank)>(
            "SELECT franchise_name, tier_id, rank FROM shortlist_entries WHERE entry_id = @entryId;",
            new { entryId }, tx);
        if (row.FranchiseName is null) return;

        connection.Execute("DELETE FROM shortlist_entries WHERE entry_id = @entryId;", new { entryId }, tx);
        // Close the gap so ranks stay a contiguous 1..n — the unique index requires it,
        // and "top 4 is the roster" is only meaningful without holes.
        connection.Execute(
            "UPDATE shortlist_entries SET rank = rank - 1 WHERE franchise_name = @fn AND tier_id = @tid AND rank > @rank;",
            new { fn = row.FranchiseName, tid = row.TierId, rank = row.Rank }, tx);
        tx.Commit();
    }

    /// <summary>
    /// Moves an entry to a new rank, resequencing the rest. The new order is computed in
    /// memory and written in two passes — every row to a negative rank first, then to its
    /// final value — because SQLite has no UPDATE...ORDER BY and enforces the unique index
    /// row by row, so shifting ranks in place collides mid-statement.
    /// </summary>
    public static void Reorder(SqliteConnection connection, long entryId, int newRank)
    {
        using var tx = connection.BeginTransaction();
        var target = connection.QuerySingleOrDefault<(string FranchiseName, int TierId)>(
            "SELECT franchise_name, tier_id FROM shortlist_entries WHERE entry_id = @entryId;",
            new { entryId }, tx);
        if (target.FranchiseName is null) return;

        var ordered = connection.Query<long>(
            "SELECT entry_id FROM shortlist_entries WHERE franchise_name = @fn AND tier_id = @tid ORDER BY rank;",
            new { fn = target.FranchiseName, tid = target.TierId }, tx).ToList();

        var from = ordered.IndexOf(entryId);
        if (from < 0) return;

        var to = Math.Clamp(newRank, 1, ordered.Count) - 1;
        if (to == from) return;

        ordered.RemoveAt(from);
        ordered.Insert(to, entryId);

        foreach (var id in ordered)
            connection.Execute("UPDATE shortlist_entries SET rank = -rank WHERE entry_id = @id;", new { id }, tx);

        for (var i = 0; i < ordered.Count; i++)
            connection.Execute("UPDATE shortlist_entries SET rank = @rank WHERE entry_id = @id;",
                new { rank = i + 1, id = ordered[i] }, tx);

        tx.Commit();
    }

    public static void SetNotes(SqliteConnection connection, long entryId, string? notes)
        => connection.Execute("UPDATE shortlist_entries SET notes = @notes WHERE entry_id = @entryId;", new { entryId, notes });

    /// <summary>
    /// Places a shortlist candidate into a roster slot. With no slot given, takes the lowest
    /// free one. Returns the slot used, or null when every slot is taken — an empty slot is
    /// deliberate, so this never evicts someone to make room.
    /// </summary>
    public static int? PlaceInRoster(SqliteConnection connection, long entryId, int slotCount, int? slot = null)
    {
        using var tx = connection.BeginTransaction();
        var target = connection.QuerySingleOrDefault<(string FranchiseName, int TierId)>(
            "SELECT franchise_name, tier_id FROM shortlist_entries WHERE entry_id = @entryId;",
            new { entryId }, tx);
        if (target.FranchiseName is null) return null;

        var taken = connection.Query<int>(
            """
            SELECT roster_slot FROM shortlist_entries
            WHERE franchise_name = @fn AND tier_id = @tid AND roster_slot IS NOT NULL
              AND entry_id <> @entryId;
            """,
            new { fn = target.FranchiseName, tid = target.TierId, entryId }, tx).ToHashSet();

        int? chosen = slot;
        if (chosen is null)
        {
            for (var s = 1; s <= slotCount; s++)
                if (!taken.Contains(s)) { chosen = s; break; }
        }
        else if (taken.Contains(chosen.Value) || chosen < 1 || chosen > slotCount)
        {
            return null;
        }
        if (chosen is null) return null;

        connection.Execute(
            "UPDATE shortlist_entries SET roster_slot = @chosen WHERE entry_id = @entryId;",
            new { chosen, entryId }, tx);
        tx.Commit();
        return chosen;
    }

    /// <summary>Returns a player to the shortlist, leaving their roster slot deliberately empty.</summary>
    public static void RemoveFromRoster(SqliteConnection connection, long entryId)
        => connection.Execute("UPDATE shortlist_entries SET roster_slot = NULL WHERE entry_id = @entryId;", new { entryId });

    /// <summary>
    /// Player search for the add box. Excludes anyone already on this team's shortlist, so
    /// a duplicate can't be picked in the first place, and carries each player's current
    /// tier for display.
    /// </summary>
    public static IReadOnlyList<ShortlistEntry> SearchPool(
        SqliteConnection connection, string franchiseName, int tierId, string query, string? sbvSeason, int limit = 25)
    {
        return connection.Query<ShortlistEntry>(
            """
            SELECT 0 AS EntryId, 0 AS Rank, pp.rsc_id AS RscId, pp.player_name AS PlayerName,
                   NULL AS Notes, pp.current_mmr AS CurrentMmr, pp.tier_id AS TierId,
                   ct.name AS Tier, pt.name AS PriorTier, sb.sbv AS Sbv, sb.season AS SbvSeason,
                   pp.contract_status AS ContractStatus, pp.franchise_name AS FranchiseName,
                   pp.keeper_round AS KeeperRound
            FROM player_pool pp
            LEFT JOIN tiers ct ON ct.tier_id = pp.tier_id
            LEFT JOIN (
                SELECT rsc_id, season, prior_tier_id, sbv,
                       ROW_NUMBER() OVER (PARTITION BY rsc_id ORDER BY season_num DESC) AS rn
                FROM sbv_snapshots
                WHERE sbv IS NOT NULL OR prior_tier_id IS NOT NULL
            ) sb ON sb.rsc_id = pp.rsc_id AND sb.rn = 1
            LEFT JOIN tiers pt ON pt.tier_id = sb.prior_tier_id
            WHERE pp.player_name LIKE @like
              AND NOT EXISTS (
                    SELECT 1 FROM shortlist_entries se
                    WHERE se.franchise_name = @franchiseName AND se.tier_id = @tierId
                      AND COALESCE(se.rsc_id, se.player_name) = pp.rsc_id)
            ORDER BY CASE WHEN pp.player_name LIKE @prefix THEN 0 ELSE 1 END,
                     pp.current_mmr DESC
            LIMIT @limit;
            """,
            new { like = $"%{query}%", prefix = $"{query}%", sbvSeason, franchiseName, tierId, limit }).ToList();
    }
}
