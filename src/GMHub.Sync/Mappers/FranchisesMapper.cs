namespace GMHub.Sync.Mappers;

public sealed record LeagueFranchise(string FranchiseName, string GmDisplayName, string? Prefix);

/// <summary>
/// Parses the Contracts/Tier Maker spreadsheet's Franchises tab: Franchise | GM | Prefix.
/// This is the canonical franchise-to-GM mapping — DraftBoardImport's Pick Origin/Owner
/// columns are GM names, not franchise names, and must be resolved against this table
/// rather than treated as franchise identities directly.
/// </summary>
public static class FranchisesMapper
{
    public static (IReadOnlyList<LeagueFranchise> Franchises, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var franchises = new List<LeagueFranchise>();
        var warnings = new List<string>();

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            if (line.Count < 2 || line.All(string.IsNullOrWhiteSpace))
                continue;

            var franchiseName = Cell(line, 0);
            var gmName = Cell(line, 1);

            if (string.IsNullOrWhiteSpace(franchiseName) || string.IsNullOrWhiteSpace(gmName))
            {
                warnings.Add($"Row {row + 1}: missing franchise or GM name — skipped.");
                continue;
            }

            franchises.Add(new LeagueFranchise(franchiseName, gmName, EmptyToNull(Cell(line, 2))));
        }

        return (franchises, warnings);
    }

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;
    private static string? EmptyToNull(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
