using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

/// <summary>One scheduled match, from one team's side.</summary>
public sealed class FixtureRow
{
    public string Tier { get; set; } = "";
    public int? TierNum { get; set; }
    public string? Conference { get; set; }
    public string MatchDay { get; set; } = "";
    public int? MatchDayNum { get; set; }
    public bool IsPreseason { get; set; }
    public string? PlayedOn { get; set; }
    public string Team { get; set; } = "";
    public string Opponent { get; set; } = "";
}

/// <summary>
/// The season's fixture list, as published in the league's schedule sheet.
///
/// Distinct from <see cref="StandingsRepository"/>'s schedule, which is built from the game log and
/// only knows about matches that have been PLAYED. This one knows what is coming.
/// </summary>
public static class SeasonFixtureRepository
{
    public static void ReplaceSeason(
        SqliteConnection connection, SqliteTransaction transaction, string season,
        IEnumerable<FixtureRow> rows, string syncedAt)
    {
        connection.Execute("DELETE FROM season_fixtures WHERE season = @season;", new { season }, transaction);

        connection.Execute(
            """
            INSERT INTO season_fixtures
                (season, tier, tier_num, conference, match_day, match_day_num,
                 is_preseason, played_on, team, opponent, synced_at)
            VALUES
                (@season, @Tier, @TierNum, @Conference, @MatchDay, @MatchDayNum,
                 @IsPreseason, @PlayedOn, @Team, @Opponent, @syncedAt);
            """,
            rows.Select(r => new
            {
                season, r.Tier, r.TierNum, r.Conference, r.MatchDay, r.MatchDayNum,
                IsPreseason = r.IsPreseason ? 1 : 0, r.PlayedOn, r.Team, r.Opponent, syncedAt
            }),
            transaction);
    }

    /// <summary>
    /// A cheap signature, so an unchanged schedule skips the rewrite. A published schedule barely
    /// changes once the season starts, and the sync runs every ten minutes.
    /// </summary>
    public static string Fingerprint(IEnumerable<FixtureRow> rows)
    {
        var list = rows as IList<FixtureRow> ?? rows.ToList();
        return string.Join("/",
            list.Count,
            list.Select(r => r.Tier).Distinct().Count(),
            list.Select(r => r.Team).Distinct().Count(),
            list.Count(r => r.IsPreseason),
            // Catches a changed date or a reshuffled opponent, which a count alone would miss.
            list.Aggregate(0L, (acc, r) =>
                acc + r.Team.Length + r.Opponent.Length + (r.PlayedOn?.GetHashCode() ?? 0) % 1000));
    }

    public static IReadOnlyList<string> Seasons(SqliteConnection connection)
        => connection.Query<string>(
            "SELECT DISTINCT season FROM season_fixtures ORDER BY season DESC;").ToList();

    public static IReadOnlyList<string> Tiers(SqliteConnection connection, string season)
        => connection.Query<string>(
            """
            SELECT tier FROM season_fixtures WHERE season = @season
            GROUP BY tier ORDER BY MIN(COALESCE(tier_num, 99)), tier;
            """, new { season }).ToList();

    /// <summary>Every fixture for one team, in playing order.</summary>
    public static IReadOnlyList<FixtureRow> ForTeam(SqliteConnection connection, string season, string team)
        => connection.Query<FixtureRow>(
            """
            SELECT tier AS Tier, tier_num AS TierNum, conference AS Conference,
                   match_day AS MatchDay, match_day_num AS MatchDayNum,
                   is_preseason AS IsPreseason, played_on AS PlayedOn,
                   team AS Team, opponent AS Opponent
            FROM season_fixtures
            WHERE season = @season AND team = @team COLLATE NOCASE
            ORDER BY COALESCE(match_day_num, 9999), match_day;
            """, new { season, team }).ToList();

    /// <summary>
    /// A whole tier's fixtures. Each match is stored from both sides, so this returns each one
    /// twice — the caller pairs them or filters to one team.
    /// </summary>
    public static IReadOnlyList<FixtureRow> ForTier(SqliteConnection connection, string season, string tier)
        => connection.Query<FixtureRow>(
            """
            SELECT tier AS Tier, tier_num AS TierNum, conference AS Conference,
                   match_day AS MatchDay, match_day_num AS MatchDayNum,
                   is_preseason AS IsPreseason, played_on AS PlayedOn,
                   team AS Team, opponent AS Opponent
            FROM season_fixtures
            WHERE season = @season AND tier = @tier COLLATE NOCASE
            ORDER BY COALESCE(match_day_num, 9999), team;
            """, new { season, tier }).ToList();

    /// <summary>
    /// The next fixtures for a set of teams from a given date — what a GM actually opens the tab
    /// to find out.
    /// </summary>
    public static IReadOnlyList<FixtureRow> Upcoming(
        SqliteConnection connection, string season, IReadOnlyList<string> teams, string fromDate, int limit)
    {
        if (teams.Count == 0) return [];

        return connection.Query<FixtureRow>(
            """
            SELECT tier AS Tier, tier_num AS TierNum, conference AS Conference,
                   match_day AS MatchDay, match_day_num AS MatchDayNum,
                   is_preseason AS IsPreseason, played_on AS PlayedOn,
                   team AS Team, opponent AS Opponent
            FROM season_fixtures
            WHERE season = @season
              AND team IN @teams COLLATE NOCASE
              AND played_on IS NOT NULL
              AND played_on >= @fromDate
            ORDER BY played_on, COALESCE(tier_num, 99)
            LIMIT @limit;
            """, new { season, teams, fromDate, limit }).ToList();
    }

    public static int Count(SqliteConnection connection, string season)
        => connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM season_fixtures WHERE season = @season;", new { season });
}
