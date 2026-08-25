using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record LeagueTeam(string TeamName, string FranchiseName, Tier Tier, double TierCap, double Used, double CapRemaining);

/// <summary>
/// Parses the Contracts/Tier Maker spreadsheet's Teams tab: the league-wide
/// team-to-franchise-to-tier mapping with caps — the piece RosterHub itself doesn't
/// carry, since RosterHub is a single franchise's own dashboard, not a league view.
/// Header: Team | Franchise | Tier | Tier Cap | Used | Cap Remaining.
/// </summary>
public static class TeamsMapper
{
    public static (IReadOnlyList<LeagueTeam> Teams, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var teams = new List<LeagueTeam>();
        var warnings = new List<string>();

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            if (line.Count < 2 || line.All(string.IsNullOrWhiteSpace))
                continue;

            var teamName = Cell(line, 0);
            var franchiseName = Cell(line, 1);
            var tierRaw = Cell(line, 2);

            if (string.IsNullOrWhiteSpace(teamName) || string.IsNullOrWhiteSpace(franchiseName))
            {
                warnings.Add($"Row {row + 1}: missing team or franchise name — skipped.");
                continue;
            }

            if (!Tiers.TryParse(tierRaw, out var tier))
            {
                warnings.Add($"Row {row + 1}: unrecognized tier '{tierRaw}' for team '{teamName}' — skipped.");
                continue;
            }

            var tierCap = ParseDouble(Cell(line, 3)) ?? 0;
            var used = ParseDouble(Cell(line, 4)) ?? 0;
            var capRemaining = ParseDouble(Cell(line, 5)) ?? (tierCap - used);

            teams.Add(new LeagueTeam(teamName, franchiseName, tier, tierCap, used, capRemaining));
        }

        return (teams, warnings);
    }

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;

    private static double? ParseDouble(string raw) => double.TryParse(raw, out var value) ? value : null;
}
