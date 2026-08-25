using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed record RosterViewPlayer(
    string RscId, string Name, double? Mmr, string? PriorTier, double? Sbv, string? ContractStatus, bool IsCaptain);

public sealed record RosterViewTier(
    int TierId, string Tier, int RankOrder, string? TeamName, double? Cap, int? TeamCount,
    IReadOnlyList<RosterViewPlayer> Roster, int ShortlistCount);

public sealed record RosterView(
    string? FranchiseName, string? GmName, string? SbvSeason, IReadOnlyList<RosterViewTier> Tiers);

public static class RosterViewRepository
{
    /// <summary>
    /// The configured franchise's teams, tier by tier, built from the app's own data model:
    /// rosters come from the Contracts player pool, caps and team counts from the tier
    /// definitions, and SBV/prior tier from whichever season's RPV snapshot is loaded.
    /// </summary>
    public static RosterView Load(SqliteConnection connection)
    {
        var franchiseName = SettingsRepository.Get(connection, "own_franchise_name");
        if (string.IsNullOrWhiteSpace(franchiseName))
            return new RosterView(null, null, null, []);

        var sbvSeason = SettingsRepository.Get(connection, "sbv_season");

        var gmName = connection.QuerySingleOrDefault<string?>(
            "SELECT gm_display_name FROM franchises WHERE franchise_name = @franchiseName;",
            new { franchiseName });

        var tierRows = connection.Query<TierRow>(
            """
            SELECT ti.tier_id AS TierId, ti.name AS TierName, ti.rank_order AS RankOrder,
                   t.name AS TeamName, td.cap AS Cap, td.team_count AS TeamCount
            FROM teams t
            JOIN tiers ti ON ti.tier_id = t.tier_id
            JOIN franchises f ON f.franchise_id = t.franchise_id
            LEFT JOIN tier_defs td ON td.tier_id = ti.tier_id
            WHERE f.franchise_name = @franchiseName
              -- Only tiers this franchise actually fields a team in. A nameless team row
              -- is not a real team, so it never shows as a tier the franchise has.
              AND t.name IS NOT NULL AND TRIM(t.name) <> ''
            ORDER BY ti.rank_order;
            """,
            new { franchiseName }).ToList();

        var playerRows = connection.Query<PlayerRow>(
            """
            SELECT pp.tier_id AS TierId, pp.rsc_id AS RscId, pp.player_name AS Name,
                   pp.current_mmr AS Mmr, pt.name AS PriorTier, sb.sbv AS Sbv,
                   pp.contract_status AS ContractStatus, pp.is_captain AS IsCaptain
            FROM player_pool pp
            LEFT JOIN sbv_snapshots sb ON sb.rsc_id = pp.rsc_id AND sb.season = @sbvSeason
            LEFT JOIN tiers pt ON pt.tier_id = sb.prior_tier_id
            WHERE pp.franchise_name = @franchiseName
            ORDER BY pp.tier_id, pp.current_mmr DESC;
            """,
            new { franchiseName, sbvSeason }).ToList();

        var shortlistCounts = connection.Query<(long TierId, long Cnt)>(
            "SELECT tier_id, COUNT(*) FROM shortlist_entries WHERE franchise_name = @franchiseName GROUP BY tier_id;",
            new { franchiseName })
            .ToDictionary(r => (int)r.TierId, r => (int)r.Cnt);

        var tiers = tierRows.Select(r => new RosterViewTier(
            (int)r.TierId, r.TierName, (int)r.RankOrder, r.TeamName, r.Cap, (int?)r.TeamCount,
            playerRows.Where(p => p.TierId == r.TierId)
                      .Select(p => new RosterViewPlayer(
                          p.RscId, p.Name, p.Mmr, p.PriorTier, p.Sbv, p.ContractStatus, p.IsCaptain != 0))
                      .ToList(),
            shortlistCounts.TryGetValue((int)r.TierId, out var c) ? c : 0)).ToList();

        return new RosterView(franchiseName, gmName, sbvSeason, tiers);
    }

    private sealed class TierRow
    {
        public long TierId { get; set; }
        public string TierName { get; set; } = string.Empty;
        public long RankOrder { get; set; }
        public string? TeamName { get; set; }
        public double? Cap { get; set; }
        public long? TeamCount { get; set; }
    }

    private sealed class PlayerRow
    {
        public long TierId { get; set; }
        public string RscId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public double? Mmr { get; set; }
        public string? PriorTier { get; set; }
        public double? Sbv { get; set; }
        public string? ContractStatus { get; set; }
        public long IsCaptain { get; set; }
    }
}
