using System.Globalization;

namespace GMHub.Sync.Mappers;

/// <summary>One player's MMR in one season.</summary>
public sealed record SeasonMmr(string RscId, double Mmr);

/// <summary>
/// Parses the "Contracts" tab of a season's RPV sheet for the MMR each player carried that
/// season. Columns are found by HEADER name, because the tab changed shape between seasons:
///   S17–S19:  Active/Returning | RSC Unique ID | Player Name | Team | Contract Length | Current MMR
///   S20 on:   Active | RSC ID | Player Name | Team | Contract Length | Current MMR
/// The tab lists everyone who has ever registered, most of them with no MMR that season;
/// those rows are skipped, so a player only has a figure for seasons they were rated in.
/// </summary>
public static class SeasonMmrMapper
{
    public static (IReadOnlyList<SeasonMmr> Rows, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        // The header is the first row naming an RSC ID column; it is the top row in every
        // season seen so far, but nothing is lost by not assuming so.
        var headerAt = -1;
        int idCol = -1, mmrCol = -1;
        for (var r = 0; r < Math.Min(grid.Count, 5) && headerAt < 0; r++)
        {
            idCol = Find(grid[r], "RSC ID", "RSC Unique ID", "RSC Id");
            mmrCol = Find(grid[r], "Current MMR", "MMR");
            if (idCol >= 0 && mmrCol >= 0) headerAt = r;
        }
        if (headerAt < 0)
        {
            warnings.Add($"Could not find RSC ID and Current MMR columns (header was: {string.Join(" | ", grid[0].Take(8))}) — skipped.");
            return ([], warnings);
        }

        var rows = new Dictionary<string, double>(StringComparer.Ordinal);
        for (var r = headerAt + 1; r < grid.Count; r++)
        {
            var line = grid[r];
            if (line.Count <= Math.Max(idCol, mmrCol)) continue;
            // Upper-cased: older sheets write "Rsc003054" where the pool holds "RSC003054".
            var id = line[idCol].Trim().ToUpperInvariant();
            if (id.Length == 0) continue;
            if (!double.TryParse(line[mmrCol].Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var mmr)) continue;
            if (mmr <= 0) continue;   // a blank written as 0 is not an MMR
            rows[id] = mmr;           // listed twice: the later line wins
        }
        return (rows.Select(kv => new SeasonMmr(kv.Key, kv.Value)).ToList(), warnings);
    }

    private static int Find(IReadOnlyList<string> header, params string[] names)
    {
        for (var i = 0; i < header.Count; i++)
            if (names.Any(n => string.Equals(header[i].Trim(), n, StringComparison.OrdinalIgnoreCase))) return i;
        return -1;
    }
}
