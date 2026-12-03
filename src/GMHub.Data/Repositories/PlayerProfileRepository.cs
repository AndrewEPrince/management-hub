using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

/// <summary>One row in the filterable player list beside the profile.</summary>
public sealed class PlayerListItem
{
    public string RscId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public long? TierId { get; set; }
    public string? Tier { get; set; }
    public double? CurrentMmr { get; set; }
    public long? KeeperRound { get; set; }
    public string? ContractStatus { get; set; }
    public string? FranchiseName { get; set; }
    public string? DiscordId { get; set; }
    /// <summary>How many seasons of stats exist, so the list can show who has a history.</summary>
    public long Seasons { get; set; }
    public long? LatestGp { get; set; }
    public long OnShortlist { get; set; }
}

/// <summary>A player's line for one season and tier.</summary>
public sealed class SeasonStat
{
    public string Season { get; set; } = string.Empty;
    public long SeasonNum { get; set; }
    public long TierId { get; set; }
    public string? Tier { get; set; }
    public string? Team { get; set; }
    public long? GamesPlayed { get; set; }
    public long? Wins { get; set; }
    public long? Losses { get; set; }
    public double? WinPct { get; set; }
    public long? Mvps { get; set; }
    public double? ScorePg { get; set; }
    public double? GoalsPg { get; set; }
    public double? AssistsPg { get; set; }
    public double? SavesPg { get; set; }
    public double? ShotsPg { get; set; }
    public double? ShootingPct { get; set; }
    public long? DemosInflicted { get; set; }
    public long? DemosTaken { get; set; }
    public long? Cycles { get; set; }
    public long? HatTricks { get; set; }
    public long? Playmakers { get; set; }
    public long? Saviors { get; set; }

    /// <summary>The season's ratings in this tier: SBV, and IDR and RPV from the RPV sheet.
    /// Null where the league's sheets have no figure for that season.</summary>
    public double? Sbv { get; set; }
    public double? Idr { get; set; }
    public double? Rpv { get; set; }

    /// <summary>The MMR the player carried that season, from the season's RPV sheet. Null
    /// before S17, and for any season the league's sheet gives them none.</summary>
    public double? Mmr { get; set; }

    /// <summary>Demos come as season totals only, so per-game is derived.</summary>
    public double? DemosInflictedPg => PerGame(DemosInflicted);
    public double? DemosTakenPg => PerGame(DemosTaken);
    private double? PerGame(long? total)
        => total is null || GamesPlayed is null or 0 ? null : total.Value / (double)GamesPlayed.Value;
}

/// <param name="Basis">"median of 7 seasons", "average of 2 seasons", or "S26 only" — so the
/// figure is never presented as more solid than the data behind it.</param>
public sealed record TypicalStat(string Key, string Label, double? Value, string Basis, bool LowerIsBetter);

/// <param name="Percentile">Rank against same-season, same-tier peers, already flipped for
/// stats where less is better.</param>
/// <param name="PeerMedian">
/// The middle value among this tier's peers on this axis. Median rather than mean: a couple of
/// extreme seasons drag an average away from what a typical player actually does.
/// </param>
/// <param name="PeerMax">
/// The highest value any peer in the tier reached on this axis — the outer edge of the radar.
///
/// The chart first used the 90th percentile here, which read well as a statistic and badly as a
/// picture: 41% of players hit the outer ring on at least one axis, and a shape flattened
/// against the edge has lost the thing a radar is for. Against the tier's best nothing can
/// overflow, and the median lands mid-chart with room to see either side of it.
/// </param>
public sealed record RadarAxis(
    string Key, string Label, double? Value, int? Percentile,
    double? PeerMedian, double? PeerMax, bool LowerIsBetter);

public sealed record PlayerProfile(
    string RscId, string PlayerName, string? Tier, double? CurrentMmr, long? KeeperRound,
    string? ContractStatus, string? FranchiseName, string? DiscordId,
    IReadOnlyList<SeasonStat> Seasons,
    IReadOnlyList<TypicalStat> Typical,
    IReadOnlyList<RadarAxis> Radar,
    string? RadarSeason, string? RadarTier, int PeerCount, int MinGamesForPeers);

/// <summary>
/// One spreadsheet row. The identity and roster columns deliberately match what the Roster
/// Planner already shows — player, tier, MMR, keeper round, SBV with its season, prior tier,
/// status — so the same vocabulary carries across the app. The stat columns are appended.
/// </summary>
public sealed class PlayerTableRow
{
    public string RscId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public long? TierId { get; set; }
    public string? Tier { get; set; }
    public double? CurrentMmr { get; set; }
    public long? KeeperRound { get; set; }
    public string? ContractStatus { get; set; }
    public string? FranchiseName { get; set; }
    public string? DiscordId { get; set; }
    public double? Sbv { get; set; }
    public string? SbvSeason { get; set; }
    public string? PriorTier { get; set; }
    public long Seasons { get; set; }
    public long OnShortlist { get; set; }

    /// <summary>Which season the stat columns came from — never assumed, always shown.</summary>
    public string? StatSeason { get; set; }
    public string? TierPlayed { get; set; }
    public long? GamesPlayed { get; set; }
    public long? Wins { get; set; }
    public long? Losses { get; set; }
    public double? WinPct { get; set; }
    public long? Mvps { get; set; }
    public double? ScorePg { get; set; }
    public double? GoalsPg { get; set; }
    public double? AssistsPg { get; set; }
    public double? SavesPg { get; set; }
    public double? ShotsPg { get; set; }
    public double? ShootingPct { get; set; }
    public long? DemosInflicted { get; set; }
    public long? DemosTaken { get; set; }
}

/// <summary>
/// One row of a tier hub, mirroring the league's own PremHub / MasterHub / EliteHub layout:
/// identity and tiering, then career aggregates, then the last three seasons side by side.
/// That last part is the point of the sheet — you judge a keeper on their trajectory, not on
/// one number.
/// </summary>
public sealed class TierHubRow
{
    public string RscId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public double? BaseMmr { get; set; }
    public double? EffectiveMmr { get; set; }
    public string? CurrentTier { get; set; }
    public long? TierId { get; set; }
    public long? CountRound { get; set; }
    public long? KeeperRound { get; set; }
    public string? Franchise { get; set; }
    public string? ContractStatus { get; set; }
    public string? DiscordId { get; set; }
    public long OnShortlist { get; set; }

    public long SeasonsPlayed { get; set; }
    public double? CareerWinPct { get; set; }
    public double? CareerSbv { get; set; }

    // The three most recent seasons the player appears in, newest first.
    public string? Season1 { get; set; }
    public string? Tier1 { get; set; }
    public double? Sbv1 { get; set; }
    public long? Gp1 { get; set; }
    public string? Season2 { get; set; }
    public string? Tier2 { get; set; }
    public double? Sbv2 { get; set; }
    public long? Gp2 { get; set; }
    public string? Season3 { get; set; }
    public string? Tier3 { get; set; }
    public double? Sbv3 { get; set; }
    public long? Gp3 { get; set; }

    // For each of those three seasons, from the tier the player played most in that season:
    // IDR and RPV, the win rate, and goals, assists and saves per game.
    public double? Idr1 { get; set; }
    public double? Rpv1 { get; set; }
    public double? WinPct1 { get; set; }
    public double? GoalsPg1 { get; set; }
    public double? AssistsPg1 { get; set; }
    public double? SavesPg1 { get; set; }
    public double? Idr2 { get; set; }
    public double? Rpv2 { get; set; }
    public double? WinPct2 { get; set; }
    public double? GoalsPg2 { get; set; }
    public double? AssistsPg2 { get; set; }
    public double? SavesPg2 { get; set; }
    public double? Idr3 { get; set; }
    public double? Rpv3 { get; set; }
    public double? WinPct3 { get; set; }
    public double? GoalsPg3 { get; set; }
    public double? AssistsPg3 { get; set; }
    public double? SavesPg3 { get; set; }

    // Across the player's whole career, weighted by games.
    public double? CareerGoalsPg { get; set; }
    public double? CareerAssistsPg { get; set; }
    public double? CareerSavesPg { get; set; }
    public double? CareerShootingPct { get; set; }
}

public static class PlayerProfileRepository
{
    /// <summary>
    /// Every player as a tier-hub row. Career win % comes from the stat sheets; SBV, the tier
    /// played and games come from the SBV snapshots, which is what the league's hubs use.
    /// </summary>
    public static IReadOnlyList<TierHubRow> TierHub(SqliteConnection connection, string? ownFranchise)
        => connection.Query<TierHubRow>(
            """
            WITH ranked AS (
                SELECT s.rsc_id, s.season, s.season_num, s.sbv, s.games_played,
                       t.name AS tier_name,
                       ROW_NUMBER() OVER (PARTITION BY s.rsc_id ORDER BY s.season_num DESC) AS rn
                FROM sbv_snapshots s
                LEFT JOIN tiers t ON t.tier_id = s.prior_tier_id
            ),
            career AS (
                SELECT rsc_id,
                       COUNT(DISTINCT season) AS seasons_played,
                       -- Weighted by games, not a mean of season percentages: a 3-game season
                       -- shouldn't count as much as a 60-game one.
                       CASE WHEN SUM(COALESCE(wins, 0) + COALESCE(losses, 0)) > 0
                            THEN CAST(SUM(COALESCE(wins, 0)) AS REAL)
                                 / SUM(COALESCE(wins, 0) + COALESCE(losses, 0))
                            END AS career_win_pct,
                       -- Career per-game output, weighted by games for the same reason. Shooting
                       -- is every goal over every shot, which is what a career percentage means.
                       SUM(goals_pg * games_played) / NULLIF(SUM(CASE WHEN goals_pg IS NOT NULL THEN games_played END), 0) AS career_goals_pg,
                       SUM(assists_pg * games_played) / NULLIF(SUM(CASE WHEN assists_pg IS NOT NULL THEN games_played END), 0) AS career_assists_pg,
                       SUM(saves_pg * games_played) / NULLIF(SUM(CASE WHEN saves_pg IS NOT NULL THEN games_played END), 0) AS career_saves_pg,
                       CAST(SUM(CASE WHEN shots > 0 THEN goals END) AS REAL) / NULLIF(SUM(CASE WHEN shots > 0 THEN shots END), 0) AS career_shooting_pct
                FROM player_stats GROUP BY rsc_id
            ),
            career_sbv AS (
                SELECT rsc_id, AVG(sbv) AS career_sbv FROM sbv_snapshots
                WHERE sbv IS NOT NULL GROUP BY rsc_id
            ),
            -- One stat line per player per season: the tier they played most in. It carries
            -- that season's IDR, RPV, win rate and per-game output for the three season blocks.
            best AS (
                SELECT ps.rsc_id, ps.season, ps.idr, ps.rpv, ps.goals_pg, ps.assists_pg, ps.saves_pg,
                       CASE WHEN COALESCE(ps.wins, 0) + COALESCE(ps.losses, 0) > 0
                            THEN CAST(COALESCE(ps.wins, 0) AS REAL) / (COALESCE(ps.wins, 0) + COALESCE(ps.losses, 0))
                            ELSE ps.win_pct END AS win_rate,
                       ROW_NUMBER() OVER (PARTITION BY ps.rsc_id, ps.season ORDER BY ps.games_played DESC) AS rn
                FROM player_stats ps
            )
            SELECT pp.rsc_id AS RscId, pp.player_name AS PlayerName,
                   pp.base_mmr AS BaseMmr, pp.effective_mmr AS EffectiveMmr,
                   ct.name AS CurrentTier, pp.tier_id AS TierId,
                   pp.count_round AS CountRound, pp.keeper_round AS KeeperRound,
                   pp.franchise_name AS Franchise, pp.contract_status AS ContractStatus,
                   pp.discord_id AS DiscordId,
                   (SELECT COUNT(*) FROM shortlist_entries se
                     WHERE se.franchise_name = @ownFranchise AND se.rsc_id = pp.rsc_id) AS OnShortlist,
                   COALESCE(c.seasons_played, 0) AS SeasonsPlayed,
                   c.career_win_pct AS CareerWinPct,
                   cs.career_sbv AS CareerSbv,
                   c.career_goals_pg AS CareerGoalsPg, c.career_assists_pg AS CareerAssistsPg,
                   c.career_saves_pg AS CareerSavesPg, c.career_shooting_pct AS CareerShootingPct,
                   r1.season AS Season1, r1.tier_name AS Tier1, r1.sbv AS Sbv1, r1.games_played AS Gp1,
                   b1.idr AS Idr1, b1.rpv AS Rpv1, b1.win_rate AS WinPct1,
                   b1.goals_pg AS GoalsPg1, b1.assists_pg AS AssistsPg1, b1.saves_pg AS SavesPg1,
                   r2.season AS Season2, r2.tier_name AS Tier2, r2.sbv AS Sbv2, r2.games_played AS Gp2,
                   b2.idr AS Idr2, b2.rpv AS Rpv2, b2.win_rate AS WinPct2,
                   b2.goals_pg AS GoalsPg2, b2.assists_pg AS AssistsPg2, b2.saves_pg AS SavesPg2,
                   r3.season AS Season3, r3.tier_name AS Tier3, r3.sbv AS Sbv3, r3.games_played AS Gp3,
                   b3.idr AS Idr3, b3.rpv AS Rpv3, b3.win_rate AS WinPct3,
                   b3.goals_pg AS GoalsPg3, b3.assists_pg AS AssistsPg3, b3.saves_pg AS SavesPg3
            FROM player_pool pp
            LEFT JOIN tiers ct ON ct.tier_id = pp.tier_id
            LEFT JOIN career c ON c.rsc_id = pp.rsc_id
            LEFT JOIN career_sbv cs ON cs.rsc_id = pp.rsc_id
            LEFT JOIN ranked r1 ON r1.rsc_id = pp.rsc_id AND r1.rn = 1
            LEFT JOIN ranked r2 ON r2.rsc_id = pp.rsc_id AND r2.rn = 2
            LEFT JOIN ranked r3 ON r3.rsc_id = pp.rsc_id AND r3.rn = 3
            LEFT JOIN best b1 ON b1.rsc_id = pp.rsc_id AND b1.season = r1.season AND b1.rn = 1
            LEFT JOIN best b2 ON b2.rsc_id = pp.rsc_id AND b2.season = r2.season AND b2.rn = 1
            LEFT JOIN best b3 ON b3.rsc_id = pp.rsc_id AND b3.season = r3.season AND b3.rn = 1
            ORDER BY pp.effective_mmr DESC, pp.base_mmr DESC, pp.player_name;
            """,
            new { ownFranchise }).ToList();

    /// <summary>Seasons with stats, newest first — the table's season picker.</summary>
    public static IReadOnlyList<string> StatSeasons(SqliteConnection connection)
        => connection.Query<string>(
            "SELECT DISTINCT season FROM player_stats ORDER BY season_num DESC;").ToList();

    /// <summary>
    /// The whole pool as a spreadsheet. <paramref name="season"/> null means "each player's
    /// most recent season that actually has rates", which is what you want when browsing a
    /// tier — otherwise everyone who sat out the latest season shows as blank.
    /// </summary>
    public static IReadOnlyList<PlayerTableRow> Table(
        SqliteConnection connection, string? ownFranchise, string? season = null)
        => connection.Query<PlayerTableRow>(
            """
            WITH latest_sbv AS (
                SELECT rsc_id, season, prior_tier_id, sbv,
                       ROW_NUMBER() OVER (PARTITION BY rsc_id ORDER BY season_num DESC) AS rn
                FROM sbv_snapshots
                WHERE sbv IS NOT NULL OR prior_tier_id IS NOT NULL
            ),
            picked_stats AS (
                SELECT *, ROW_NUMBER() OVER (
                           PARTITION BY rsc_id
                           -- Prefer a row with real rates, then the newest season, then the
                           -- tier the player actually played most games in.
                           ORDER BY CASE WHEN score_pg IS NULL THEN 1 ELSE 0 END,
                                    season_num DESC,
                                    COALESCE(games_played, 0) DESC) AS rn
                FROM player_stats
                WHERE @season IS NULL OR season = @season
            )
            SELECT pp.rsc_id AS RscId, pp.player_name AS PlayerName, pp.tier_id AS TierId,
                   ct.name AS Tier, pp.current_mmr AS CurrentMmr, pp.keeper_round AS KeeperRound,
                   pp.contract_status AS ContractStatus, pp.franchise_name AS FranchiseName,
                   pp.discord_id AS DiscordId,
                   sb.sbv AS Sbv, sb.season AS SbvSeason, pt.name AS PriorTier,
                   (SELECT COUNT(DISTINCT s2.season) FROM player_stats s2 WHERE s2.rsc_id = pp.rsc_id) AS Seasons,
                   (SELECT COUNT(*) FROM shortlist_entries se
                     WHERE se.franchise_name = @ownFranchise AND se.rsc_id = pp.rsc_id) AS OnShortlist,
                   st.season AS StatSeason, stt.name AS TierPlayed,
                   st.games_played AS GamesPlayed, st.wins AS Wins, st.losses AS Losses,
                   st.win_pct AS WinPct, st.mvps AS Mvps,
                   st.score_pg AS ScorePg, st.goals_pg AS GoalsPg, st.assists_pg AS AssistsPg,
                   st.saves_pg AS SavesPg, st.shots_pg AS ShotsPg, st.shooting_pct AS ShootingPct,
                   st.demos_inflicted AS DemosInflicted, st.demos_taken AS DemosTaken
            FROM player_pool pp
            LEFT JOIN tiers ct ON ct.tier_id = pp.tier_id
            LEFT JOIN latest_sbv sb ON sb.rsc_id = pp.rsc_id AND sb.rn = 1
            LEFT JOIN tiers pt ON pt.tier_id = sb.prior_tier_id
            LEFT JOIN picked_stats st ON st.rsc_id = pp.rsc_id AND st.rn = 1
            LEFT JOIN tiers stt ON stt.tier_id = st.tier_id
            -- MMR order, not tier order: both consumers re-sort, and tier-first puts the
            -- untiered free agents at the top where they help nobody.
            ORDER BY pp.current_mmr DESC, pp.player_name;
            """,
            new { ownFranchise, season }).ToList();

    /// <summary>
    /// Peers need enough games to be a fair comparison. Without a floor, someone with two
    /// games and one lucky shot tops every shooting-percentage ranking.
    /// </summary>
    public const int MinGamesForPeers = 10;

    /// <summary>A median needs a few points to mean anything; below this an average is honest.</summary>
    private const int MinSeasonsForMedian = 3;

    /// <summary>Seasons this thin distort a career figure more than they inform it.</summary>
    private const int MinGamesForTypical = 5;

    /// <summary>
    /// The eight radar axes, and which way each one runs. Demos taken and losses are better
    /// LOW — a player who is rarely demoed sits near the bottom of the raw distribution, and
    /// colouring that as a weakness would invert the truth.
    /// </summary>
    public static readonly (string Key, string Label, bool LowerIsBetter)[] RadarAxes =
    [
        ("score_pg", "Score", false),
        ("goals_pg", "Goals", false),
        ("assists_pg", "Assists", false),
        ("saves_pg", "Saves", false),
        ("shots_pg", "Shots", false),
        ("shooting_pct", "Shooting %", false),
        // Short labels: these sit at the edge of the radar where a long one gets clipped.
        ("demos_inflicted_pg", "Demos dealt", false),
        ("demos_taken_pg", "Demos taken", true),
    ];

    public static IReadOnlyList<PlayerListItem> List(
        SqliteConnection connection, string? ownFranchise, string? search = null, int limit = 400)
        => connection.Query<PlayerListItem>(
            """
            SELECT pp.rsc_id AS RscId, pp.player_name AS PlayerName, pp.tier_id AS TierId,
                   t.name AS Tier, pp.current_mmr AS CurrentMmr, pp.keeper_round AS KeeperRound,
                   pp.contract_status AS ContractStatus, pp.franchise_name AS FranchiseName,
                   pp.discord_id AS DiscordId,
                   (SELECT COUNT(DISTINCT s.season) FROM player_stats s WHERE s.rsc_id = pp.rsc_id) AS Seasons,
                   (SELECT s.games_played FROM player_stats s WHERE s.rsc_id = pp.rsc_id
                     ORDER BY s.season_num DESC, s.games_played DESC LIMIT 1) AS LatestGp,
                   (SELECT COUNT(*) FROM shortlist_entries se
                     WHERE se.franchise_name = @ownFranchise AND se.rsc_id = pp.rsc_id) AS OnShortlist
            FROM player_pool pp
            LEFT JOIN tiers t ON t.tier_id = pp.tier_id
            WHERE (@search IS NULL OR pp.player_name LIKE @like)
            ORDER BY pp.current_mmr DESC, pp.player_name
            LIMIT @limit;
            """,
            new { ownFranchise, search, like = $"%{search}%", limit }).ToList();

    public static PlayerProfile? Load(SqliteConnection connection, string rscId)
    {
        var who = connection.QuerySingleOrDefault<PlayerListItem>(
            """
            SELECT pp.rsc_id AS RscId, pp.player_name AS PlayerName, pp.tier_id AS TierId,
                   t.name AS Tier, pp.current_mmr AS CurrentMmr, pp.keeper_round AS KeeperRound,
                   pp.contract_status AS ContractStatus, pp.franchise_name AS FranchiseName,
                   pp.discord_id AS DiscordId, 0 AS Seasons, NULL AS LatestGp, 0 AS OnShortlist
            FROM player_pool pp LEFT JOIN tiers t ON t.tier_id = pp.tier_id
            WHERE pp.rsc_id = @rscId;
            """, new { rscId });
        if (who is null) return null;

        var seasons = connection.Query<SeasonStat>(
            """
            SELECT s.season AS Season, s.season_num AS SeasonNum, s.tier_id AS TierId,
                   t.name AS Tier, s.team AS Team, s.games_played AS GamesPlayed,
                   s.wins AS Wins, s.losses AS Losses, s.win_pct AS WinPct, s.mvps AS Mvps,
                   s.score_pg AS ScorePg, s.goals_pg AS GoalsPg, s.assists_pg AS AssistsPg,
                   s.saves_pg AS SavesPg, s.shots_pg AS ShotsPg, s.shooting_pct AS ShootingPct,
                   s.demos_inflicted AS DemosInflicted, s.demos_taken AS DemosTaken,
                   s.cycles AS Cycles, s.hat_tricks AS HatTricks,
                   s.playmakers AS Playmakers, s.saviors AS Saviors,
                   -- This tier's own SBV where the RPV sheet gave one; otherwise the single
                   -- figure held for the whole season.
                   COALESCE(s.sbv, (SELECT sb.sbv FROM sbv_snapshots sb
                                    WHERE sb.rsc_id = s.rsc_id AND sb.season = s.season)) AS Sbv,
                   s.idr AS Idr, s.rpv AS Rpv,
                   (SELECT m.mmr FROM player_season_mmr m
                    WHERE m.rsc_id = s.rsc_id AND m.season = s.season) AS Mmr
            FROM player_stats s
            LEFT JOIN tiers t ON t.tier_id = s.tier_id
            WHERE s.rsc_id = @rscId
            ORDER BY s.season_num DESC, s.games_played DESC;
            """, new { rscId }).ToList();

        var typical = BuildTypical(seasons);

        // The radar describes the most recent season the player actually has rates for.
        var latest = seasons.FirstOrDefault(s => s.ScorePg is not null)
                     ?? seasons.FirstOrDefault();
        var (radar, peerCount) = latest is null
            ? ([], 0)
            : BuildRadar(connection, latest);

        return new PlayerProfile(
            who.RscId, who.PlayerName, who.Tier, who.CurrentMmr, who.KeeperRound,
            who.ContractStatus, who.FranchiseName, who.DiscordId,
            seasons, typical, radar,
            latest?.Season, latest?.Tier, peerCount, MinGamesForPeers);
    }

    /// <summary>
    /// A representative figure per stat. Median where there are enough seasons to have one,
    /// otherwise the average, and the basis is reported alongside so a single-season figure
    /// is never mistaken for a career one.
    /// </summary>
    private static List<TypicalStat> BuildTypical(List<SeasonStat> seasons)
    {
        // Thin seasons distort more than they inform, but if that leaves nothing at all,
        // fall back to everything rather than showing blanks.
        var usable = seasons.Where(s => (s.GamesPlayed ?? 0) >= MinGamesForTypical).ToList();
        if (usable.Count == 0) usable = seasons;

        (string Key, string Label, Func<SeasonStat, double?> Pick, bool Low)[] specs =
        [
            ("score", "Score / game", s => s.ScorePg, false),
            ("goals", "Goals / game", s => s.GoalsPg, false),
            ("assists", "Assists / game", s => s.AssistsPg, false),
            ("saves", "Saves / game", s => s.SavesPg, false),
            ("shots", "Shots / game", s => s.ShotsPg, false),
            ("shooting_pct", "Shooting %", s => s.ShootingPct, false),
            ("demos_inflicted", "Demos inflicted / game", s => s.DemosInflictedPg, false),
            ("demos_taken", "Demos taken / game", s => s.DemosTakenPg, true),
            ("win_pct", "Win %", s => s.WinPct, false),
        ];

        var result = new List<TypicalStat>();
        foreach (var (key, label, pick, low) in specs)
        {
            var values = usable.Select(pick).Where(v => v is not null).Select(v => v!.Value).ToList();
            if (values.Count == 0)
            {
                result.Add(new TypicalStat(key, label, null, "no data", low));
                continue;
            }

            if (values.Count >= MinSeasonsForMedian)
                result.Add(new TypicalStat(key, label, Median(values), $"median of {values.Count} seasons", low));
            else if (values.Count > 1)
                result.Add(new TypicalStat(key, label, values.Average(), $"average of {values.Count} seasons", low));
            else
            {
                var only = usable.First(s => pick(s) is not null);
                result.Add(new TypicalStat(key, label, values[0], $"{only.Season} only", low));
            }
        }
        return result;
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }


    /// <summary>
    /// Each axis as a percentile against everyone who played that season in that tier with at
    /// least <see cref="MinGamesForPeers"/> games.
    /// </summary>
    private static (List<RadarAxis> Axes, int PeerCount) BuildRadar(
        SqliteConnection connection, SeasonStat latest)
    {
        var peers = connection.Query<SeasonStat>(
            """
            SELECT s.season AS Season, s.season_num AS SeasonNum, s.tier_id AS TierId,
                   s.games_played AS GamesPlayed, s.win_pct AS WinPct,
                   s.score_pg AS ScorePg, s.goals_pg AS GoalsPg, s.assists_pg AS AssistsPg,
                   s.saves_pg AS SavesPg, s.shots_pg AS ShotsPg, s.shooting_pct AS ShootingPct,
                   s.demos_inflicted AS DemosInflicted, s.demos_taken AS DemosTaken
            FROM player_stats s
            WHERE s.season = @season AND s.tier_id = @tierId
              AND COALESCE(s.games_played, 0) >= @minGames;
            """,
            new { season = latest.Season, tierId = latest.TierId, minGames = MinGamesForPeers }).ToList();

        Func<SeasonStat, double?> Picker(string key) => key switch
        {
            "score_pg" => s => s.ScorePg,
            "goals_pg" => s => s.GoalsPg,
            "assists_pg" => s => s.AssistsPg,
            "saves_pg" => s => s.SavesPg,
            "shots_pg" => s => s.ShotsPg,
            "shooting_pct" => s => s.ShootingPct,
            "demos_inflicted_pg" => s => s.DemosInflictedPg,
            "demos_taken_pg" => s => s.DemosTakenPg,
            _ => _ => null
        };

        var axes = new List<RadarAxis>();
        foreach (var (key, label, lowerIsBetter) in RadarAxes)
        {
            var pick = Picker(key);
            var mine = pick(latest);
            var values = peers.Select(pick).Where(v => v is not null).Select(v => v!.Value).ToList();

            int? percentile = null;
            double? peerMedian = null;
            double? peerMax = null;

            if (values.Count > 0)
            {
                peerMedian = Median(values);
                peerMax = values.Max();
            }

            if (mine is not null && values.Count > 0)
            {
                // The player is in this list themselves whenever they met the games floor, and
                // ranking someone against their own row is meaningless — it also caps the best
                // in a tier below 100, because they would count as tied with themselves.
                var selfCounted = (latest.GamesPlayed ?? 0) >= MinGamesForPeers ? 1 : 0;
                var others = values.Count - selfCounted;

                if (others > 0)
                {
                    var below = values.Count(v => v < mine.Value);
                    var level = values.Count(v => v == mine.Value) - selfCounted;

                    // Ties count half, the midrank convention. Counting only peers strictly
                    // below put a player who is exactly average a few points under 50 — enough
                    // that the number on the axis disagreed with the picture, which plots them
                    // right on the median line. It is also the fairer reading: players sharing
                    // a value are level with each other, not each behind the others.
                    var raw = (int)Math.Round(100.0 * (below + level / 2.0) / others);

                    // Flipped for stats where less is better, so a high percentile always reads
                    // as "good" no matter which way the underlying number runs.
                    percentile = lowerIsBetter ? 100 - raw : raw;
                }
            }

            axes.Add(new RadarAxis(key, label, mine, percentile, peerMedian, peerMax, lowerIsBetter));
        }

        return (axes, peers.Count);
    }
}
