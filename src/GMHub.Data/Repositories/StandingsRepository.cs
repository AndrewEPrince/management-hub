using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed record StandingRow(
    string Team, int? TierId, string? Tier, string? Franchise, string? Conference, string? Division,
    int? GamesPlayed, int? Wins, int? Losses, double? WinPct, double? Pwe,
    double? Sbv, double? TeamScore, double? Points,
    int? Goals, int? Assists, int? Saves, int? Shots, double? ShootingPct,
    int? GoalsAgainst, int? ShotsAgainst);

public sealed record MatchRow(
    int? TierId, string Tier, int MatchNumber, string Team, string Opponent,
    int Games, int Wins, int Losses, int? GoalsFor, int? GoalsAgainst);

public static class StandingsRepository
{
    public static void ReplaceStandingsForSeason(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<StandingRow> rows, string syncedAt)
    {
        connection.Execute("DELETE FROM standings WHERE season = @season;", new { season }, transaction);

        var seasonNum = SbvRepository.SeasonNumber(season) ?? 0;

        connection.Execute(
            """
            INSERT OR REPLACE INTO standings
                (season, season_num, tier_id, tier, team, franchise, conference, division,
                 games_played, wins, losses, win_pct, pwe, sbv, team_score, points,
                 goals, assists, saves, shots, shooting_pct, goals_against, shots_against, synced_at)
            VALUES
                (@season, @seasonNum, @TierId, @Tier, @Team, @Franchise, @Conference, @Division,
                 @GamesPlayed, @Wins, @Losses, @WinPct, @Pwe, @Sbv, @TeamScore, @Points,
                 @Goals, @Assists, @Saves, @Shots, @ShootingPct, @GoalsAgainst, @ShotsAgainst, @syncedAt);
            """,
            rows.Select(r => new
            {
                season, seasonNum, r.TierId, r.Tier, r.Team, r.Franchise, r.Conference, r.Division,
                r.GamesPlayed, r.Wins, r.Losses, r.WinPct, r.Pwe, r.Sbv, r.TeamScore, r.Points,
                r.Goals, r.Assists, r.Saves, r.Shots, r.ShootingPct, r.GoalsAgainst, r.ShotsAgainst,
                syncedAt
            }),
            transaction);
    }

    public static void ReplaceScheduleForSeason(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<MatchRow> rows, string syncedAt)
    {
        connection.Execute("DELETE FROM schedule_matches WHERE season = @season;", new { season }, transaction);

        var seasonNum = SbvRepository.SeasonNumber(season) ?? 0;

        connection.Execute(
            """
            INSERT OR REPLACE INTO schedule_matches
                (season, season_num, tier_id, tier, match_number, team, opponent,
                 games, wins, losses, goals_for, goals_against, synced_at)
            VALUES
                (@season, @seasonNum, @TierId, @Tier, @MatchNumber, @Team, @Opponent,
                 @Games, @Wins, @Losses, @GoalsFor, @GoalsAgainst, @syncedAt);
            """,
            rows.Select(r => new
            {
                season, seasonNum, r.TierId, r.Tier, r.MatchNumber, r.Team, r.Opponent,
                r.Games, r.Wins, r.Losses, r.GoalsFor, r.GoalsAgainst, syncedAt
            }),
            transaction);
    }

    /// <summary>
    /// A cheap signature of a season's standings. The newest season has to be re-read every
    /// sync because it is still gaining games, but most of those reads find nothing new — the
    /// league plays on a weekly cadence and the sync runs every ten minutes. Comparing this
    /// against the stored value lets an unchanged season skip the delete-and-reinsert entirely,
    /// so the table is only rewritten when a result has actually landed.
    /// </summary>
    public static string StandingsFingerprint(IEnumerable<StandingRow> rows)
    {
        var list = rows as IList<StandingRow> ?? rows.ToList();
        return string.Join("/",
            list.Count,
            list.Sum(r => r.GamesPlayed ?? 0),
            list.Sum(r => r.Wins ?? 0),
            list.Sum(r => r.Losses ?? 0),
            list.Sum(r => r.Goals ?? 0),
            list.Sum(r => r.Shots ?? 0));
    }

    public static string ScheduleFingerprint(IEnumerable<MatchRow> rows)
    {
        var list = rows as IList<MatchRow> ?? rows.ToList();
        return string.Join("/",
            list.Count,
            list.Sum(r => r.Games),
            list.Sum(r => r.Wins),
            list.Sum(r => (long)(r.GoalsFor ?? 0)),
            list.Max(r => (long?)r.MatchNumber) ?? 0);
    }

    /// <summary>
    /// Every season's stored standings signature, so a preseason copy can be recognised.
    ///
    /// A new season's sheet starts life as a duplicate of the finished one before it, carrying
    /// last season's results under this season's name until real games are played. Stored
    /// blindly, that invents a completed season out of nothing — the app then shows a full
    /// table of results for a season that has not started.
    /// </summary>
    /// <remarks>
    /// Computed from the stored ROWS, not from the cached signatures in app_settings. Those can
    /// legitimately be absent — a season loaded before the cache existed, or a cache cleared by
    /// hand — and a missing entry would silently disable the duplicate check rather than
    /// failing loudly. The rows are the truth; the cache is only an optimisation.
    ///
    /// Must stay in step with <see cref="StandingsFingerprint"/>, including its treatment of
    /// nulls as zero.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> StoredStandingsFingerprints(SqliteConnection connection)
        => connection.Query(
            """
            SELECT season AS Season,
                   COUNT(*) || '/' ||
                   SUM(COALESCE(games_played, 0)) || '/' ||
                   SUM(COALESCE(wins, 0))         || '/' ||
                   SUM(COALESCE(losses, 0))       || '/' ||
                   SUM(COALESCE(goals, 0))        || '/' ||
                   SUM(COALESCE(shots, 0))        AS Fingerprint
            FROM standings GROUP BY season;
            """)
            .ToDictionary(r => (string)r.Season, r => (string)r.Fingerprint,
                StringComparer.OrdinalIgnoreCase);

    public static void DeleteStandingsSeason(SqliteConnection connection, string season)
    {
        using var tx = connection.BeginTransaction();
        connection.Execute("DELETE FROM standings WHERE season = @season;", new { season }, tx);
        connection.Execute("DELETE FROM schedule_matches WHERE season = @season;", new { season }, tx);
        connection.Execute("DELETE FROM app_settings WHERE key IN (@a, @b);",
            new { a = $"standings_fp_{season}", b = $"schedule_fp_{season}" }, tx);
        tx.Commit();
    }

    /// <summary>Seasons already stored, so a sync can skip re-reading finished ones.</summary>
    public static IReadOnlyList<string> LoadedStandingsSeasons(SqliteConnection connection)
        => connection.Query<string>(
            "SELECT DISTINCT season FROM standings ORDER BY season_num DESC;").ToList();

    public static IReadOnlyList<string> LoadedScheduleSeasons(SqliteConnection connection)
        => connection.Query<string>(
            "SELECT DISTINCT season FROM schedule_matches ORDER BY season_num DESC;").ToList();

    // ---- read side ----

    public sealed class StandingsView
    {
        public string Season { get; set; } = string.Empty;
        public string Team { get; set; } = string.Empty;
        public string? Tier { get; set; }
        public long? TierId { get; set; }
        public string? Franchise { get; set; }
        public string? Conference { get; set; }
        public string? Division { get; set; }
        public long? GamesPlayed { get; set; }
        public long? Wins { get; set; }
        public long? Losses { get; set; }
        public double? WinPct { get; set; }
        public double? Sbv { get; set; }
        public long? Goals { get; set; }
        public long? GoalsAgainst { get; set; }
        public double? ShootingPct { get; set; }
        public long IsMine { get; set; }

        /// <summary>Position within the tier, computed here so the UI never re-derives it.</summary>
        public long Rank { get; set; }

        /// <summary>How many teams that tier holds, so a rank reads as "15 of 28".</summary>
        public long TierSize { get; set; }
    }

    public sealed class ScheduleView
    {
        public string Season { get; set; } = string.Empty;
        public string Tier { get; set; } = string.Empty;
        public long MatchNumber { get; set; }
        public string Team { get; set; } = string.Empty;
        public string Opponent { get; set; } = string.Empty;
        public long Games { get; set; }
        public long Wins { get; set; }
        public long Losses { get; set; }
        public long? GoalsFor { get; set; }
        public long? GoalsAgainst { get; set; }
        public string? OpponentFranchise { get; set; }
    }

    /// <summary>
    /// The tiers a season actually holds, in the league's own order. Tiers the app doesn't know
    /// (older seasons ran "Major" and "Minor") sort last rather than being dropped.
    /// </summary>
    public static IReadOnlyList<string> Tiers(SqliteConnection connection, string season)
        => connection.Query<string>(
            """
            SELECT tier FROM standings
            WHERE season = @season AND tier IS NOT NULL AND tier <> ''
            GROUP BY tier
            ORDER BY COALESCE(MIN(tier_id), 99), tier;
            """, new { season }).ToList();

    public static IReadOnlyList<string> Seasons(SqliteConnection connection)
        => connection.Query<string>(
            "SELECT DISTINCT season FROM standings ORDER BY season_num DESC;").ToList();

    /// <summary>
    /// The standings table for one season. Rank is assigned per tier by win percentage, with
    /// games played breaking ties — a 4-0 team is not ahead of a 40-2 one on percentage alone.
    /// </summary>
    public static IReadOnlyList<StandingsView> Standings(
        SqliteConnection connection, string season, string? ownFranchise, string? tier = null)
        => connection.Query<StandingsView>(
            """
            SELECT season AS Season, team AS Team, tier AS Tier, tier_id AS TierId,
                   franchise AS Franchise, conference AS Conference, division AS Division,
                   games_played AS GamesPlayed, wins AS Wins, losses AS Losses,
                   win_pct AS WinPct, sbv AS Sbv, goals AS Goals, goals_against AS GoalsAgainst,
                   shooting_pct AS ShootingPct,
                   CASE WHEN franchise = @ownFranchise THEN 1 ELSE 0 END AS IsMine,
                   ROW_NUMBER() OVER (
                       PARTITION BY tier
                       ORDER BY win_pct DESC, games_played DESC, wins DESC
                   ) AS Rank,
                   COUNT(*) OVER (PARTITION BY tier) AS TierSize
            FROM standings
            WHERE season = @season AND (@tier IS NULL OR tier = @tier)
            ORDER BY COALESCE(tier_id, 99), Rank;
            """, new { season, ownFranchise, tier }).ToList();

    /// <summary>
    /// One team's season. Matches are stored from both sides, so this needs no OR-join — the
    /// rows for a team are already that team's own view of its fixtures.
    /// </summary>
    public static IReadOnlyList<ScheduleView> Schedule(
        SqliteConnection connection, string season, string tier, string team)
        => connection.Query<ScheduleView>(
            """
            SELECT m.season AS Season, m.tier AS Tier, m.match_number AS MatchNumber,
                   m.team AS Team, m.opponent AS Opponent, m.games AS Games,
                   m.wins AS Wins, m.losses AS Losses,
                   m.goals_for AS GoalsFor, m.goals_against AS GoalsAgainst,
                   s.franchise AS OpponentFranchise
            FROM schedule_matches m
            LEFT JOIN standings s
                   ON s.season = m.season AND s.tier = m.tier AND s.team = m.opponent
            WHERE m.season = @season AND m.tier = @tier AND m.team = @team
            ORDER BY m.match_number;
            """, new { season, tier, team }).ToList();

    /// <summary>
    /// One franchise's teams across every tier it fields, each with its position in that tier.
    /// The rank has to be computed over the whole tier and then filtered down to the franchise —
    /// filtering first would rank each team against only its own franchise and call every one
    /// of them first.
    /// </summary>
    public static IReadOnlyList<StandingsView> Franchise(
        SqliteConnection connection, string season, string franchise)
        => connection.Query<StandingsView>(
            """
            WITH ranked AS (
                SELECT season, team, tier, tier_id, franchise, conference, division,
                       games_played, wins, losses, win_pct, sbv, goals, goals_against, shooting_pct,
                       ROW_NUMBER() OVER (
                           PARTITION BY tier ORDER BY win_pct DESC, games_played DESC, wins DESC
                       ) AS rn,
                       COUNT(*) OVER (PARTITION BY tier) AS tier_size
                FROM standings
                WHERE season = @season
            )
            SELECT season AS Season, team AS Team, tier AS Tier, tier_id AS TierId,
                   franchise AS Franchise, conference AS Conference, division AS Division,
                   games_played AS GamesPlayed, wins AS Wins, losses AS Losses,
                   win_pct AS WinPct, sbv AS Sbv, goals AS Goals, goals_against AS GoalsAgainst,
                   shooting_pct AS ShootingPct,
                   1 AS IsMine, rn AS Rank, tier_size AS TierSize
            FROM ranked
            WHERE franchise = @franchise
            ORDER BY COALESCE(tier_id, 99), rn;
            """, new { season, franchise }).ToList();

    /// <summary>
    /// A franchise's teams as they are RIGHT NOW, from the Contracts sheet rather than from
    /// standings.
    ///
    /// Standings only exist once a season has been played, so during preseason the newest
    /// standings are last season's — and reading a franchise's teams from them shows last
    /// season's tiers. That is not a small discrepancy: when the league adds a tier every team
    /// shifts up one, so every row is wrong and any team promoted into the new tier is missing
    /// altogether.
    ///
    /// Shaped as <see cref="StandingsView"/> so the view renders it the same way; the record
    /// fields are simply null, because no games have been played to fill them.
    /// </summary>
    public static IReadOnlyList<StandingsView> FranchiseTeams(
        SqliteConnection connection, string season, string franchise)
        => connection.Query<StandingsView>(
            """
            SELECT @season AS Season, t.name AS Team, ti.name AS Tier, t.tier_id AS TierId,
                   f.franchise_name AS Franchise, 1 AS IsMine, 0 AS Rank,
                   (SELECT COUNT(*) FROM teams x WHERE x.tier_id = t.tier_id) AS TierSize
            FROM teams t
            JOIN franchises f ON f.franchise_id = t.franchise_id
            LEFT JOIN tiers ti ON ti.tier_id = t.tier_id
            WHERE f.franchise_name = @franchise COLLATE NOCASE
            ORDER BY COALESCE(t.tier_id, 99), t.name;
            """, new { season, franchise }).ToList();

    /// <summary>Every tier the CURRENT team list covers, in league order.</summary>
    public static IReadOnlyList<string> CurrentTiers(SqliteConnection connection)
        => connection.Query<string>(
            """
            SELECT ti.name FROM tiers ti
            WHERE EXISTS (SELECT 1 FROM teams t WHERE t.tier_id = ti.tier_id)
            ORDER BY ti.rank_order;
            """).ToList();

    /// <summary>
    /// A whole tier's teams as they stand now, for a season with no results yet — so the league
    /// table can still answer "who is in my tier this season".
    /// </summary>
    public static IReadOnlyList<StandingsView> CurrentTierTeams(
        SqliteConnection connection, string season, string? own, string? tier)
        => connection.Query<StandingsView>(
            """
            SELECT @season AS Season, t.name AS Team, ti.name AS Tier, t.tier_id AS TierId,
                   f.franchise_name AS Franchise,
                   CASE WHEN f.franchise_name = @own COLLATE NOCASE THEN 1 ELSE 0 END AS IsMine,
                   0 AS Rank,
                   (SELECT COUNT(*) FROM teams x WHERE x.tier_id = t.tier_id) AS TierSize
            FROM teams t
            JOIN franchises f ON f.franchise_id = t.franchise_id
            LEFT JOIN tiers ti ON ti.tier_id = t.tier_id
            WHERE (@tier IS NULL OR ti.name = @tier COLLATE NOCASE)
            ORDER BY COALESCE(t.tier_id, 99), t.name;
            """, new { season, own, tier }).ToList();

    /// <param name="FromRoster">
    /// True when this player has no stat line for the season — they are on the roster but have
    /// not played. Their counting stats are genuinely zero rather than unknown.
    /// </param>
    public sealed class TeamPlayerRow
    {
        public string PlayerName { get; set; } = string.Empty;
        public string? RscId { get; set; }
        public double? Sbv { get; set; }
        public long? GamesPlayed { get; set; }
        public long? Wins { get; set; }
        public long? Losses { get; set; }
        public double? WinPct { get; set; }
        public long? Goals { get; set; }
        public long? Assists { get; set; }
        public long? Saves { get; set; }
        /// <summary>IDR and RPV for this season in this tier, from the RPV sheet. Null when
        /// that sheet has not been read for the season, or has no figure for the player.</summary>
        public double? Idr { get; set; }
        public double? Rpv { get; set; }
        public long? Mmr { get; set; }
        public long FromRoster { get; set; }

        /// <summary>
        /// The team, or teams, the stat line covers, exactly as the sheet gives it. When it
        /// lists more than one ("Forge Defenders / Kirin") the numbers are the player's whole
        /// season in that tier — the sheet does not split them by team, so neither can the
        /// app, and the screen says so rather than passing them off as games for this team.
        /// </summary>
        public string? StatTeams { get; set; }
    }

    /// <summary>
    /// A team's squad for a season, with each player's stats where they have any.
    ///
    /// For the CURRENT season the squad is the Contracts roster and nothing else — that sheet is
    /// what says who plays here now. Someone traded away earlier in the season is no longer on
    /// the team, however many games they played in a shirt, so they are not in its squad; their
    /// games still count towards the team's record, which is what the standings are for.
    ///
    /// For a PAST season there is no roster to read — Contracts describes today — so the squad
    /// is whoever actually played for the team that season. Folding today's roster into a past
    /// season would put this year's signings onto last year's team.
    /// </summary>
    public static IReadOnlyList<TeamPlayerRow> TeamPlayers(
        SqliteConnection connection, string season, string team, string? currentSeason = null)
    {
        var includeRoster = currentSeason is not null
            && string.Equals(season, currentSeason, StringComparison.OrdinalIgnoreCase);

        return connection.Query<TeamPlayerRow>(
            """
            WITH squad AS (
                -- The current season's squad is the roster, full stop.
                SELECT p.rsc_id AS rsc_id, p.player_name AS player_name
                FROM player_pool p
                WHERE @includeRoster = 1 AND p.team_name = @team COLLATE NOCASE
                UNION
                -- A past season has no roster to read, so it is whoever played.
                SELECT s.rsc_id, s.player_name
                FROM player_stats s
                WHERE @includeRoster = 0 AND s.season = @season
                  AND instr(lower(' / ' || s.team || ' / '), lower(' / ' || @team || ' / ')) > 0
            )
            SELECT COALESCE(ps.player_name, sq.player_name) AS PlayerName,
                   sq.rsc_id AS RscId,
                   COALESCE(ps.sbv, sbv.sbv) AS Sbv,   -- this tier's own SBV when held
                   ps.games_played AS GamesPlayed,
                   ps.wins AS Wins, ps.losses AS Losses, ps.win_pct AS WinPct,
                   ps.goals AS Goals, ps.assists AS Assists, ps.saves AS Saves,
                   ps.idr AS Idr, ps.rpv AS Rpv,
                   pool.current_mmr AS Mmr,
                   CASE WHEN ps.rsc_id IS NULL THEN 1 ELSE 0 END AS FromRoster,
                   ps.team AS StatTeams
            FROM squad sq
            -- A player who changed teams inside a tier has ONE stat line for the season, and
            -- the sheet names every team on it: "Forge Defenders / Kirin". Matching the team
            -- name exactly missed that line altogether, so a traded player showed as never
            -- having played. The team is looked for as one of the names in the list — whole
            -- names only, so "Kirin" does not match a team called "Kirin Tor".
            LEFT JOIN player_stats ps
                   ON ps.rsc_id = sq.rsc_id AND ps.season = @season
                  AND instr(lower(' / ' || ps.team || ' / '), lower(' / ' || @team || ' / ')) > 0
            LEFT JOIN sbv_snapshots sbv
                   ON sbv.rsc_id = sq.rsc_id AND sbv.season = @season
            LEFT JOIN player_pool pool ON pool.rsc_id = sq.rsc_id
            -- Played first, most games at the top; anyone yet to play sits below them.
            ORDER BY COALESCE(ps.games_played, -1) DESC, PlayerName;
            """, new { season, team, includeRoster = includeRoster ? 1 : 0 }).ToList();
    }

    /// <summary>Which (tier, team) pairs have a schedule at all, so the UI can offer only those.</summary>
    public static IReadOnlyList<string> ScheduleTiers(SqliteConnection connection, string season)
        => connection.Query<string>(
            "SELECT DISTINCT tier FROM schedule_matches WHERE season = @season ORDER BY tier;",
            new { season }).ToList();
}
