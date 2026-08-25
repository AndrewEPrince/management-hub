using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

/// <param name="Team">The team that made the pick — how a franchise's own picks are identified.</param>
public sealed record DraftedPlayer(
    string RscId, string PlayerName, Tier? Tier, string TierText,
    int? Round, int? Pick, string? Team, string? DiscordId);

/// <summary>
/// Reads a franchise's Draft Planner "Draft Board Data" tab:
/// Tier | Round # | Pick # | Pick / Round | Pick Owner | Team | RSC ID | Player Name |
/// Discord ID | Bot Command | Announced? | …
///
/// This is the only place the league's sheets connect a PICK to the PLAYER taken with it — the
/// Draft Layout's Picks tab lists slots and owners but names a player only for keepers.
///
/// A second tier table sits to the right of the same tab, so columns are found by header name
/// and the first "Tier" wins; reading by position would pick up the wrong block partway across.
/// </summary>
public static class DraftBoardMapper
{
    public static (IReadOnlyList<DraftedPlayer> Players, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        var idCol = Find(header, "RSC ID", "RSC Id");
        var nameCol = Find(header, "Player Name", "Name");

        if (idCol is null || nameCol is null)
        {
            warnings.Add("Draft Board Data: no RSC ID / Player Name columns "
                + $"(header: {string.Join(" | ", header.Take(10))}) — skipped.");
            return ([], warnings);
        }

        var tierCol = Find(header, "Tier");
        var roundCol = Find(header, "Round #", "Round");
        var pickCol = Find(header, "Pick #", "Pick");
        var teamCol = Find(header, "Team");
        var discordCol = Find(header, "Discord ID", "Discord Id");

        var rows = new List<DraftedPlayer>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            var rscId = Cell(line, idCol.Value).ToUpperInvariant();
            var name = Cell(line, nameCol.Value);
            if (rscId.Length == 0 || name.Length == 0) continue;

            // A player is drafted once. A repeat is a stale row left over from a re-run of the
            // board, and the FIRST is the one whose pick number is real.
            if (!seen.Add(rscId)) continue;

            var tierText = tierCol is null ? "" : Cell(line, tierCol.Value);
            rows.Add(new DraftedPlayer(
                rscId, name,
                Tiers.TryParse(tierText, out var tier) ? tier : null,
                tierText,
                Int(line, roundCol), Int(line, pickCol),
                Text(line, teamCol), Text(line, discordCol)));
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
        var v = Cell(row, col.Value);
        return v.Length == 0 ? null : v;
    }

    private static int? Int(IReadOnlyList<string> row, int? col)
    {
        if (col is null) return null;
        var v = Cell(row, col.Value).Replace(",", "");
        return int.TryParse(v, out var n) ? n : null;
    }
}
