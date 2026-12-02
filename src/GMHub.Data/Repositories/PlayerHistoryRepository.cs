using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

/// <summary>One line of a player's record: a season in a tier, or the all-seasons line.</summary>
public sealed class PastSeason
{
    public string Season { get; set; } = "";
    public long SeasonNum { get; set; }
    public string? Tier { get; set; }
    public string? Team { get; set; }
    public long? GamesPlayed { get; set; }
    public long? Wins { get; set; }
    public long? Losses { get; set; }
    public double? WinPct { get; set; }
    public double? Sbv { get; set; }
    public double? GoalsPg { get; set; }
    public double? AssistsPg { get; set; }
    public double? SavesPg { get; set; }
}

/// <summary>
/// A player's past seasons as the scouting view shows them: record, SBV and per-game output,
/// with one line across all of them at the top.
/// </summary>
public static class PlayerHistoryRepository
{
    /// <summary>Newest season first. Only seasons actually played: a season with no games is
    /// a sheet row, not a record, and would put a line of blanks at the top.</summary>
    public static IReadOnlyList<PastSeason> Seasons(SqliteConnection connection, string rscId)
        => connection.Query<PastSeason>(
            """
            SELECT s.season AS Season, s.season_num AS SeasonNum, t.name AS Tier, s.team AS Team,
                   s.games_played AS GamesPlayed, s.wins AS Wins, s.losses AS Losses,
                   s.win_pct AS WinPct, sb.sbv AS Sbv,
                   s.goals_pg AS GoalsPg, s.assists_pg AS AssistsPg, s.saves_pg AS SavesPg
            FROM player_stats s
            LEFT JOIN tiers t ON t.tier_id = s.tier_id
            LEFT JOIN sbv_snapshots sb ON sb.rsc_id = s.rsc_id AND sb.season = s.season
            WHERE s.rsc_id = @rscId AND COALESCE(s.games_played, 0) > 0
            ORDER BY s.season_num DESC, s.games_played DESC;
            """, new { rscId }).ToList();

    /// <summary>
    /// The all-seasons line. Each figure is averaged the way that figure honestly averages:
    ///   * Games, wins and losses are totals, and win % is those wins over those games — not
    ///     the mean of the seasons' percentages, which would let a 4-game season count as
    ///     much as a 40-game one.
    ///   * Goals, assists and saves per game are weighted by games for the same reason, which
    ///     makes them the true career per-game rate.
    ///   * SBV is a per-season rating rather than a per-game count, so it is the plain mean of
    ///     the seasons that have one — the same career SBV the Players tab shows. A season
    ///     split across two tiers has one SBV and is counted once.
    /// Null when there is nothing to average.
    /// </summary>
    public static PastSeason? Average(IReadOnlyList<PastSeason> seasons)
    {
        if (seasons.Count == 0) return null;

        var games = seasons.Sum(s => s.GamesPlayed ?? 0);
        var wins = seasons.Sum(s => s.Wins ?? 0);
        var losses = seasons.Sum(s => s.Losses ?? 0);
        var sbvs = seasons.Where(s => s.Sbv is not null)
            .GroupBy(s => s.Season).Select(g => g.First().Sbv!.Value).ToList();

        return new PastSeason
        {
            Season = "All",
            GamesPlayed = games,
            Wins = wins,
            Losses = losses,
            WinPct = wins + losses == 0 ? null : (double)wins / (wins + losses),
            Sbv = sbvs.Count == 0 ? null : sbvs.Average(),
            GoalsPg = PerGame(seasons, s => s.GoalsPg),
            AssistsPg = PerGame(seasons, s => s.AssistsPg),
            SavesPg = PerGame(seasons, s => s.SavesPg),
        };
    }

    private static double? PerGame(IReadOnlyList<PastSeason> seasons, Func<PastSeason, double?> rate)
    {
        var have = seasons.Where(s => rate(s) is not null && (s.GamesPlayed ?? 0) > 0).ToList();
        var games = have.Sum(s => s.GamesPlayed!.Value);
        return games == 0 ? null : have.Sum(s => rate(s)!.Value * s.GamesPlayed!.Value) / games;
    }
}
