using System.Globalization;
using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record PlayerStatRow(
    string RscId, string? PlayerName, Tier Tier, string? Team,
    int? GamesPlayed, int? Wins, int? Losses, double? WinPct, int? Mvps,
    double? Score, double? Goals, double? Assists, double? Saves, double? Shots, double? ShootingPct,
    double? ScorePg, double? GoalsPg, double? AssistsPg, double? SavesPg, double? ShotsPg,
    int? Cycles, int? HatTricks, int? Playmakers, int? Saviors,
    int? DemosInflicted, int? DemosTaken);

/// <summary>
/// Reads a season's "Stats" tab:
/// Tier | RSC ID | Name | Team | GP | W | L | Win% | MVPs | Pts | Goals | Assists | Saves |
/// Shots | Shot % | PPG | GPG | APG | SvPG | ShPG | Cycles | Hat Tricks | Playmakers |
/// Saviors | DI | DT
///
/// Columns are found by header name, not position — twenty-one seasons of sheets were built
/// by different people and the layouts drift. Anything the header doesn't name comes back
/// null rather than being read out of the wrong column.
/// </summary>
public static class PlayerStatsMapper
{
    public static (IReadOnlyList<PlayerStatRow> Rows, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        var tierCol = Find(header, "Tier");
        var idCol = Find(header, "RSC ID", "RSC Id");

        if (tierCol is null || idCol is null)
        {
            warnings.Add("Stats tab: no Tier / RSC ID columns "
                + $"(header: {string.Join(" | ", header.Take(8))}) — skipped.");
            return ([], warnings);
        }

        var nameCol = Find(header, "Name", "Player Name");
        var teamCol = Find(header, "Team", "Team(s)");
        var gpCol = Find(header, "GP");
        var wCol = Find(header, "W");
        var lCol = Find(header, "L");
        var winPctCol = Find(header, "Win%", "W%", "WP");
        var mvpCol = Find(header, "MVPs", "MVP");
        // Two vocabularies in play. The RPV sheets spell them out ("Pts", "Goals"); the SPV
        // season sheets abbreviate ("P", "G") in a 48-column layout. Exact matching keeps
        // "G" from colliding with "GP".
        var ptsCol = Find(header, "Pts", "P", "Points");
        var goalsCol = Find(header, "Goals", "G");
        var assistsCol = Find(header, "Assists", "A");
        var savesCol = Find(header, "Saves", "Sv");
        var shotsCol = Find(header, "Shots", "Sh", "S");
        var shotPctCol = Find(header, "Shot %", "Shot%", "Shooting %", "Sh%", "S%");
        // Older sheets write per-game rates as "P/G"; newer ones as "PPG".
        var ppgCol = Find(header, "PPG", "P/G");
        var gpgCol = Find(header, "GPG", "G/G");
        var apgCol = Find(header, "APG", "A/G");
        var svpgCol = Find(header, "SvPG", "Sv/G");
        var shpgCol = Find(header, "ShPG", "S/G");
        var cyclesCol = Find(header, "Cycles", "Cycle");
        var hatCol = Find(header, "Hat Tricks", "Hat Trick");
        var playCol = Find(header, "Playmakers", "Playmaker");
        var savCol = Find(header, "Saviors", "Savior");
        var diCol = Find(header, "DI");
        var dtCol = Find(header, "DT");

        if (ppgCol is null && gpCol is null)
            warnings.Add("Stats tab: neither per-game rates nor games played — averages will be blank.");

        var rows = new List<PlayerStatRow>();
        // A player can legitimately appear once per tier, so dedupe on both.
        var seen = new HashSet<(string, Tier)>();

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            var rscId = Cell(line, idCol.Value).ToUpperInvariant();
            if (rscId.Length == 0) continue;
            if (!Tiers.TryParse(Cell(line, tierCol.Value), out var tier)) continue;
            if (!seen.Add((rscId, tier))) continue;

            rows.Add(new PlayerStatRow(
                rscId,
                Text(line, nameCol), tier, Text(line, teamCol),
                Int(line, gpCol), Int(line, wCol), Int(line, lCol), Num(line, winPctCol), Int(line, mvpCol),
                Num(line, ptsCol), Num(line, goalsCol), Num(line, assistsCol), Num(line, savesCol),
                Num(line, shotsCol), Fraction(line, shotPctCol),
                Num(line, ppgCol), Num(line, gpgCol), Num(line, apgCol), Num(line, svpgCol), Num(line, shpgCol),
                Int(line, cyclesCol), Int(line, hatCol), Int(line, playCol), Int(line, savCol),
                Int(line, diCol), Int(line, dtCol)));
        }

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

    private static string? Text(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return null;
        // Multi-team cells are newline-joined in the sheet; flatten so they stay one line.
        var v = Cell(row, col.Value).Replace("\n", " / ").Trim();
        return v.Length == 0 ? null : v;
    }

    private static double? Num(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return null;
        var v = Cell(row, col.Value).Replace(",", "").Replace("%", "").Trim();
        if (v.Length == 0) return null;
        return double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    /// <summary>
    /// Reads a percentage as a 0-1 fraction. The sheets disagree: newer seasons store
    /// shooting percentage as <c>0.37</c>, older ones as <c>32.1%</c>. Mixing the two scales
    /// in one column would make every percentile and average meaningless, so both are
    /// normalised here. A shooting percentage above 150% is impossible, which is what makes
    /// the bare-number case safe to detect.
    /// </summary>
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
