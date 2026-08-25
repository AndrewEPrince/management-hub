using System.Globalization;
using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record ScheduleMatchRow(
    Tier? Tier, string TierText, int MatchNumber, string Team, string Opponent,
    int Games, int Wins, int Losses, int? GoalsFor, int? GoalsAgainst);

/// <summary>
/// Folds a season's "game_Data" tab into one row per team per match.
///
/// The tab is one row per PLAYER per GAME:
/// RSC ID | Name | Tier | Team | Team Against | Match # | Game # | Win | Loss | MVP | P | G |
/// A | Sv | Sh | tm_G | opp_G | TS | opp_S
///
/// So a single game of a 3v3 match appears six times — three rows for each side — and the
/// team-level columns (Win, tm_G, opp_G) are repeated identically on each of a side's rows.
/// That means the fold has to go through two levels: collapse the player rows down to one
/// result per GAME first, then aggregate the games into a MATCH. Summing tm_G straight off
/// the player rows would triple every scoreline.
/// </summary>
public static class ScheduleMapper
{
    public static (IReadOnlyList<ScheduleMatchRow> Rows, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        var tierCol = Find(header, "Tier");
        var teamCol = Find(header, "Team");
        var oppCol = Find(header, "Team Against", "Opponent", "Team_Against");
        var matchCol = Find(header, "Match #", "Match#", "Match");
        var gameCol = Find(header, "Game #", "Game#", "Game");

        if (teamCol is null || oppCol is null || matchCol is null || gameCol is null)
        {
            warnings.Add("game_Data tab: need Team, Team Against, Match # and Game # "
                + $"(header: {string.Join(" | ", header.Take(10))}) — skipped.");
            return ([], warnings);
        }

        var winCol = Find(header, "Win", "W");
        var lossCol = Find(header, "Loss", "L");
        var tmGCol = Find(header, "tm_G", "Team G", "GF");
        var oppGCol = Find(header, "opp_G", "GA");

        // (tier, match, team, opponent) -> game number -> that game's team-level result.
        var matches = new Dictionary<MatchKey, Dictionary<int, GameResult>>();
        var selfMatches = 0;
        var brokenCells = 0;

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            var team = Cell(line, teamCol.Value);
            var opponent = Cell(line, oppCol.Value);
            if (team.Length == 0 || opponent.Length == 0) continue;

            // The source is hand-maintained and carries a handful of corrupt rows per season.
            // Both cases below are impossible rather than merely unusual, so they are dropped
            // instead of being folded into a phantom fixture — but they are counted and
            // reported, because silently repairing the league's sheet would hide a real error
            // from the person who can actually fix it.
            if (IsSpreadsheetError(team) || IsSpreadsheetError(opponent)) { brokenCells++; continue; }
            if (string.Equals(team, opponent, StringComparison.OrdinalIgnoreCase)) { selfMatches++; continue; }

            var match = Int(line, matchCol);
            var game = Int(line, gameCol);
            if (match is null || game is null) continue;

            var tierText = tierCol is null ? "" : Cell(line, tierCol.Value);
            var key = new MatchKey(tierText, match.Value, team, opponent);

            if (!matches.TryGetValue(key, out var games))
                matches[key] = games = [];

            // Every player row for one side of one game carries the same team-level values,
            // so the first row seen settles the game and the rest only confirm it.
            if (games.ContainsKey(game.Value)) continue;

            games[game.Value] = new GameResult(
                Won: Flag(line, winCol),
                Lost: Flag(line, lossCol),
                GoalsFor: Int(line, tmGCol),
                GoalsAgainst: Int(line, oppGCol));
        }

        var rows = new List<ScheduleMatchRow>(matches.Count);
        foreach (var (key, games) in matches)
        {
            var wins = games.Values.Count(g => g.Won);
            var losses = games.Values.Count(g => g.Lost);

            // Wins and losses are counted from their own flags rather than one being derived
            // as (games - other). A game whose result columns are blank is real and played,
            // so it stays in the game count without being silently scored as a loss.
            rows.Add(new ScheduleMatchRow(
                Tier: Tiers.TryParse(key.TierText, out var tier) ? tier : null,
                TierText: key.TierText,
                MatchNumber: key.Match,
                Team: key.Team,
                Opponent: key.Opponent,
                Games: games.Count,
                Wins: wins,
                Losses: losses,
                GoalsFor: Sum(games.Values.Select(g => g.GoalsFor)),
                GoalsAgainst: Sum(games.Values.Select(g => g.GoalsAgainst))));
        }

        if (selfMatches > 0)
            warnings.Add($"game_Data: {selfMatches} row(s) list a team against itself — dropped.");
        if (brokenCells > 0)
            warnings.Add($"game_Data: {brokenCells} row(s) have a spreadsheet error in the team "
                + "or opponent cell — dropped.");

        // A team plays one opponent per match. More than one means the log disagrees with
        // itself, and there is no way to tell which is right, so both are kept and the
        // conflict is reported rather than resolved by guessing.
        foreach (var conflict in rows
            .GroupBy(r => (r.TierText, r.MatchNumber, r.Team))
            .Where(g => g.Count() > 1))
        {
            warnings.Add($"game_Data: {conflict.Key.TierText} match {conflict.Key.MatchNumber} lists "
                + $"{conflict.Key.Team} against {string.Join(" and ", conflict.Select(c => c.Opponent))} "
                + "— kept both, the source disagrees with itself.");
        }

        return (rows
            .OrderBy(r => r.TierText, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.MatchNumber)
            .ThenBy(r => r.Team, StringComparer.OrdinalIgnoreCase)
            .ToList(), warnings);
    }

    /// <summary>
    /// A formula that failed leaves its error literal in the cell, and it reads as a perfectly
    /// ordinary team name to anything doing string comparison.
    /// </summary>
    private static readonly string[] ErrorLiterals =
        ["#N/A", "#REF", "#VALUE", "#DIV/0", "#NAME", "#NULL", "#NUM", "#ERROR", "#GETTING_DATA"];

    private static bool IsSpreadsheetError(string value)
        => ErrorLiterals.Any(e => value.StartsWith(e, StringComparison.OrdinalIgnoreCase));

    private readonly record struct MatchKey(string TierText, int Match, string Team, string Opponent);

    private readonly record struct GameResult(bool Won, bool Lost, int? GoalsFor, int? GoalsAgainst);

    /// <summary>Null when no game carried a figure, rather than a misleading zero.</summary>
    private static int? Sum(IEnumerable<int?> values)
    {
        var present = values.Where(v => v is not null).Select(v => v!.Value).ToList();
        return present.Count == 0 ? null : present.Sum();
    }

    private static int? Find(IReadOnlyList<string> header, params string[] names)
    {
        for (var i = 0; i < header.Count; i++)
            if (names.Any(n => string.Equals(header[i].Trim(), n, StringComparison.OrdinalIgnoreCase)))
                return i;
        return null;
    }

    private static string Cell(IReadOnlyList<string> row, int col)
        => col < row.Count ? row[col].Trim() : string.Empty;

    /// <summary>The sheet marks a result with 1 and leaves the other column blank.</summary>
    private static bool Flag(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return false;
        var v = Cell(row, col.Value);
        return v.Length > 0
            && !v.Equals("0", StringComparison.Ordinal)
            && !v.Equals("FALSE", StringComparison.OrdinalIgnoreCase);
    }

    private static int? Int(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return null;
        var v = Cell(row, col.Value).Replace(",", "").Trim();
        if (v.Length == 0) return null;
        return double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
            ? (int)Math.Round(d) : null;
    }
}
