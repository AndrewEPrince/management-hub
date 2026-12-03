using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

/// <summary>One player's ratings in one tier for a season.</summary>
public sealed record RpvRating(string RscId, Tier Tier, double? Idr, double? Rpv, double? Sbv = null);

/// <summary>
/// Parses the "Aggregate RPV" tab of a season's RPV sheet: one row per player per tier, with
/// their IDR and RPV. Columns are located by HEADER name, like every other sheet, so a
/// column added or moved does not put one figure under another's heading.
/// </summary>
public static class RpvAggregateMapper
{
    public static (IReadOnlyList<RpvRating> Rows, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        int? Col(string name)
        {
            for (var i = 0; i < header.Count; i++)
                if (string.Equals(header[i].Trim(), name, StringComparison.OrdinalIgnoreCase)) return i;
            return null;
        }

        var idCol = Col("RSC ID");
        var tierCol = Col("Tier");
        var idrCol = Col("IDR");
        var rpvCol = Col("RPV");
        var sbvCol = Col("SBV");   // the same tab gives SBV per tier; taken when it is there

        if (idCol is null || tierCol is null || (idrCol is null && rpvCol is null))
        {
            warnings.Add($"Could not find RSC ID, Tier and IDR/RPV columns (header was: {string.Join(" | ", header.Take(12))}) — skipped.");
            return ([], warnings);
        }

        var rows = new List<RpvRating>();
        for (var r = 1; r < grid.Count; r++)
        {
            var line = grid[r];
            var rscId = Cell(line, idCol.Value).Trim().ToUpperInvariant();
            if (rscId.Length == 0) continue;
            if (!Tiers.TryParse(Cell(line, tierCol.Value), out var tier)) continue;

            var idr = idrCol is null ? null : Number(Cell(line, idrCol.Value));
            var rpv = rpvCol is null ? null : Number(Cell(line, rpvCol.Value));
            // A row with neither figure says nothing; leaving it out keeps "not rated" as
            // blank rather than storing a pair of nulls that look like a read.
            var sbv = sbvCol is null ? null : Number(Cell(line, sbvCol.Value));
            if (idr is null && rpv is null && sbv is null) continue;

            rows.Add(new RpvRating(rscId, tier, idr, rpv, sbv));
        }
        return (rows, warnings);
    }

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;

    private static double? Number(string raw)
        => double.TryParse(raw.Trim(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
}
