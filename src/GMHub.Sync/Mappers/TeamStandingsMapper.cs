using System.Globalization;
using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

/// <param name="TierText">
/// The tier exactly as the sheet wrote it, kept alongside the parsed enum. The league adds
/// tiers (Legend arrived this way), and a tier the enum doesn't know yet would otherwise be
/// stored as a null with no name — its teams would silently disappear from the standings
/// rather than showing up under an unfamiliar heading.
/// </param>
public sealed record TeamStandingRow(
    string Team, Tier? Tier, string TierText, string? Franchise, string? Conference, string? Division,
    int? GamesPlayed, int? Wins, int? Losses, double? WinPct, double? Pwe,
    double? Sbv, double? TeamScore, double? Points,
    int? Goals, int? Assists, int? Saves, int? Shots, double? ShootingPct,
    int? GoalsAgainst, int? ShotsAgainst);

/// <summary>
/// Reads a season SBV sheet's "Team Stats" tab:
/// Team | Tier | Franchise | Conf | Division | SBV | TS | GP | PWE | WP | W | L | P | SP |
/// NP | G | A | Sv | S | S% | …rate columns… | opp_G | … | opp_S | …
///
/// Columns are located by header name for the same reason every other mapper does it: the
/// sheets span many seasons and the layouts drift. The single-letter names here make exact
/// matching essential — "S" (shots), "Sv" (saves), "SBV" and "S%" would all collide under a
/// prefix or contains test, as would "P" against "PWE" and "G" against "GP".
/// </summary>
public static class TeamStandingsMapper
{
    public static (IReadOnlyList<TeamStandingRow> Rows, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        var teamCol = Find(header, "Team");
        if (teamCol is null)
        {
            warnings.Add("Team Stats tab: no Team column "
                + $"(header: {string.Join(" | ", header.Take(8))}) — skipped.");
            return ([], warnings);
        }

        var tierCol = Find(header, "Tier");
        var franchiseCol = Find(header, "Franchise", "Franchise(s)");
        var confCol = Find(header, "Conf", "Conference", "Conf.");
        var divCol = Find(header, "Division", "Div");
        var sbvCol = Find(header, "SBV");
        var tsCol = Find(header, "TS");
        var gpCol = Find(header, "GP");
        var pweCol = Find(header, "PWE");
        var wpCol = Find(header, "WP", "Win%", "W%");
        var wCol = Find(header, "W");
        var lCol = Find(header, "L");
        var pCol = Find(header, "P", "Pts", "Points");
        var gCol = Find(header, "G", "Goals");
        var aCol = Find(header, "A", "Assists");
        var svCol = Find(header, "Sv", "Saves");
        var sCol = Find(header, "S", "Shots");
        var spctCol = Find(header, "S%", "Shot %", "Shooting %");
        var oppGCol = Find(header, "opp_G");
        var oppSCol = Find(header, "opp_S");

        var rows = new List<TeamStandingRow>();
        var unknownTiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Team names repeat across tiers, so a team is only unique with its tier alongside.
        var seen = new HashSet<(string, string)>(
            EqualityComparer<(string, string)>.Default);

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            var team = Cell(line, teamCol.Value);
            if (team.Length == 0) continue;

            var tierText = tierCol is null ? "" : Cell(line, tierCol.Value);
            if (!seen.Add((team, tierText))) continue;

            var known = Tiers.TryParse(tierText, out var tier);
            if (!known && tierText.Length > 0) unknownTiers.Add(tierText);

            rows.Add(new TeamStandingRow(
                Team: team,
                Tier: known ? tier : null,
                TierText: tierText,
                Franchise: Text(line, franchiseCol),
                Conference: Text(line, confCol),
                Division: Text(line, divCol),
                GamesPlayed: Int(line, gpCol),
                Wins: Int(line, wCol),
                Losses: Int(line, lCol),
                WinPct: Fraction(line, wpCol),
                Pwe: Fraction(line, pweCol),
                Sbv: Num(line, sbvCol),
                TeamScore: Num(line, tsCol),
                Points: Num(line, pCol),
                Goals: Int(line, gCol),
                Assists: Int(line, aCol),
                Saves: Int(line, svCol),
                Shots: Int(line, sCol),
                ShootingPct: Fraction(line, spctCol),
                GoalsAgainst: Int(line, oppGCol),
                ShotsAgainst: Int(line, oppSCol)));
        }

        if (unknownTiers.Count > 0)
            warnings.Add($"Team Stats tab: tier(s) not in the app's tier list — {string.Join(", ", unknownTiers)}. "
                + "Their teams are still stored and shown, but ordering and tier filters will "
                + "treat them as unranked until the tier is added.");

        return (rows, warnings);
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

    /// <summary>
    /// The sheet writes "N/A" in Division for tiers that don't use divisions. Storing that
    /// as text would put the literal string "N/A" on screen next to real division names.
    /// </summary>
    private static string? Text(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return null;
        var v = Cell(row, col.Value).Replace("\n", " / ").Trim();
        return v.Length == 0 || v.Equals("N/A", StringComparison.OrdinalIgnoreCase) ? null : v;
    }

    private static double? Num(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return null;
        var v = Cell(row, col.Value).Replace(",", "").Replace("%", "").Trim();
        if (v.Length == 0) return null;
        return double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    /// <summary>Same two-scale problem the player stats have: "0.450" here, "45.0%" there.</summary>
    private static double? Fraction(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return null;
        var raw = Cell(row, col.Value);
        if (raw.Length == 0) return null;

        var hadPercent = raw.Contains('%');
        var v = Num(row, col);
        if (v is null) return null;
        return hadPercent || v > 1.5 ? v / 100.0 : v;
    }

    private static int? Int(IReadOnlyList<string> row, int? col)
    {
        var d = Num(row, col);
        return d is null ? null : (int)Math.Round(d.Value);
    }
}
