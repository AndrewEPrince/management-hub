using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record PoolPlayer(
    string RscId, string PlayerName, string? FranchiseName, string? TeamName,
    Tier? Tier, double? BaseMmr, double? CurrentMmr, string? ContractStatus,
    int? ContractLength, bool IsCaptain);

/// <summary>
/// Parses the Contracts spreadsheet's "Contracts" tab — the authoritative roster of who
/// is on which team, and the app's player pool for search.
/// Header: RSC ID | Player Name | Franchise | Team | Base MMR | Current MMR |
///         Contract Status | Contract Length | Waiver End | Tier | Captain
/// The same shape parses "Master Contracts" (free agents), which has an extra leading
/// "Active" column and no Tier/Captain — pass the matching column offsets.
/// </summary>
public static class ContractsMapper
{
    public static (IReadOnlyList<PoolPlayer> Players, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var players = new List<PoolPlayer>();
        var warnings = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            if (line.Count < 2 || line.All(string.IsNullOrWhiteSpace)) continue;

            var rscId = Cell(line, 0).Trim();
            var name = Cell(line, 1).Trim();
            if (string.IsNullOrWhiteSpace(rscId) || string.IsNullOrWhiteSpace(name))
                continue; // silently skip structural blanks — this tab has many

            if (!seen.Add(rscId))
            {
                warnings.Add($"Contracts row {row + 1}: duplicate RSC ID '{rscId}' ({name}) — kept the first.");
                continue;
            }

            Tier? tier = Tiers.TryParse(Cell(line, 9), out var parsedTier) ? parsedTier : null;

            players.Add(new PoolPlayer(
                RscId: rscId,
                PlayerName: name,
                FranchiseName: EmptyToNull(Cell(line, 2)),
                TeamName: EmptyToNull(Cell(line, 3)),
                Tier: tier,
                BaseMmr: ParseDouble(Cell(line, 4)),
                CurrentMmr: ParseDouble(Cell(line, 5)),
                ContractStatus: EmptyToNull(Cell(line, 6)),
                ContractLength: ParseInt(Cell(line, 7)),
                IsCaptain: string.Equals(Cell(line, 10), "TRUE", StringComparison.OrdinalIgnoreCase)));
        }

        return (players, warnings);
    }

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;
    private static string? EmptyToNull(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static double? ParseDouble(string raw) => double.TryParse(raw, out var v) ? v : null;
    private static int? ParseInt(string raw) => int.TryParse(raw, out var v) ? v : null;
}
