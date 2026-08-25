namespace GMHub.Sync.Mappers;

public sealed record PlayerDiscord(string RscId, string DiscordId);

/// <summary>
/// Reads the league's player registry (the Contracts sheet's MMS tab:
/// RSC ID | Player Name | Discord ID | 3v3 Active/Returning).
///
/// Only the RSC ID and Discord ID are taken — names and active flags already come from
/// Contracts, and the registry covers every player who has ever signed, most of whom aren't
/// in the current pool.
/// </summary>
public static class PlayerDiscordMapper
{
    public static (IReadOnlyList<PlayerDiscord> Players, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        var idCol = Find(header, "RSC ID", "RSC Id");
        var discordCol = Find(header, "Discord ID", "Discord Id", "DiscordID");

        if (idCol is null || discordCol is null)
        {
            warnings.Add("Player registry: no RSC ID / Discord ID columns "
                + $"(header: {string.Join(" | ", header.Take(6))}) — Discord mentions will be missing.");
            return ([], warnings);
        }

        var players = new List<PlayerDiscord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var row = 1; row < grid.Count; row++)
        {
            var rscId = Cell(grid[row], idCol.Value);
            var discordId = Cell(grid[row], discordCol.Value);
            if (rscId.Length == 0 || discordId.Length == 0) continue;

            // Discord snowflakes are numeric. Anything else is a stray note in the column
            // and would produce a broken mention.
            if (!discordId.All(char.IsDigit)) continue;

            // The registry is append-only and has re-registrations; the first row for an
            // RSC ID wins, matching the sheet's own top-down reading.
            if (seen.Add(rscId.ToUpperInvariant()))
                players.Add(new PlayerDiscord(rscId.ToUpperInvariant(), discordId));
        }

        return (players, warnings);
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
}
