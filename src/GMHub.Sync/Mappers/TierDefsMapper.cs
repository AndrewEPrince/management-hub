using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record TierDef(Tier Tier, int? TeamCount, double? MaxMmr, double? MinMmr);

/// <summary>
/// Parses the Contracts spreadsheet's "Tiers" tab — the league's own tier definition table.
/// Header: Tier | Teams | Min FA/Team | Ideal Δ | Max MMR | Min MMR | Δ | T Max MMR
/// The "Teams" count is what pick valuation needs for within-round position, replacing
/// the previous approach of counting rows in the Franchise Hub's DraftBoardImport mirror.
/// </summary>
public static class TierDefsMapper
{
    public static (IReadOnlyList<TierDef> Tiers, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var defs = new List<TierDef>();
        var warnings = new List<string>();

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            if (line.Count == 0 || line.All(string.IsNullOrWhiteSpace)) continue;

            var tierRaw = Cell(line, 0);
            if (!Core.Domain.Tiers.TryParse(tierRaw, out var tier))
            {
                // "Totals" is a summary row the sheet ends with, not a missing tier.
                if (!string.IsNullOrWhiteSpace(tierRaw)
                    && !tierRaw.Trim().Equals("Totals", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add($"Tiers row {row + 1}: unrecognized tier '{tierRaw}' — skipped.");
                }
                continue;
            }

            defs.Add(new TierDef(
                Tier: tier,
                TeamCount: ParseInt(Cell(line, 1)),
                MaxMmr: ParseDouble(Cell(line, 4)),
                MinMmr: ParseDouble(Cell(line, 5))));
        }

        return (defs, warnings);
    }

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;
    private static double? ParseDouble(string raw) => double.TryParse(raw, out var v) ? v : null;
    private static int? ParseInt(string raw) => int.TryParse(raw, out var v) ? v : null;
}
