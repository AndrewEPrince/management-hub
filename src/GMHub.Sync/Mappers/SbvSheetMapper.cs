using System.Text.RegularExpressions;
using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record SbvSnapshot(
    string RscId, string PlayerName, Tier? PriorTier, double? Sbv, int? GamesPlayed, double? Rpv);

/// <summary>
/// Parses a season's SBV spreadsheet ("Player Stats" tab). Columns are located by HEADER
/// NAME rather than position, because the layout changed between generations of the sheet:
///   S26:  Tier | RSC ID | Player Name | Team(s) | Franchise(s) | Conf. | Div | SBV | TS | GP | ...
///   S13:  RSC Id | Name | Tier | Team(s) | Franchise(s) | Conference | SBV | TS | GP | ...
/// RSC IDs are upper-cased on the way in: older sheets write "Rsc003054" while the player
/// pool holds "RSC003054", and SQLite's TEXT comparison is case-sensitive, so without this
/// the older seasons would silently fail to join.
/// </summary>
public static class SbvSheetMapper
{
    public static (IReadOnlyList<SbvSnapshot> Snapshots, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        int? Col(params string[] names)
        {
            for (var i = 0; i < header.Count; i++)
            {
                var h = header[i].Trim();
                if (names.Any(n => string.Equals(h, n, StringComparison.OrdinalIgnoreCase)))
                    return i;
            }
            return null;
        }

        var idCol = Col("RSC ID", "RSC Id", "RSCID");
        var nameCol = Col("Player Name", "Name");
        var tierCol = Col("Tier");
        var sbvCol = Col("SBV");
        var gpCol = Col("GP");

        if (idCol is null || sbvCol is null)
        {
            warnings.Add($"Could not find RSC ID and SBV columns (header was: {string.Join(" | ", header.Take(12))}) — skipped.");
            return ([], warnings);
        }

        // Keyed by RSC ID, because a player who moved tiers mid-season appears once per tier
        // and only one row can represent the season.
        var byPlayer = new Dictionary<string, SbvSnapshot>(StringComparer.OrdinalIgnoreCase);

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            var rscId = Cell(line, idCol.Value).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(rscId)) continue;

            var candidate = new SbvSnapshot(
                RscId: rscId,
                PlayerName: nameCol is null ? "" : Cell(line, nameCol.Value).Trim(),
                PriorTier: tierCol is not null && Tiers.TryParse(Cell(line, tierCol.Value), out var t) ? t : null,
                Sbv: ParseDouble(Cell(line, sbvCol.Value)),
                GamesPlayed: gpCol is null ? null : ParseInt(Cell(line, gpCol.Value)),
                Rpv: null);

            // The row with the MOST GAMES wins, not the first one listed. A player can turn
            // out once for a team in one tier and play a full season in another — n0maa's S21
            // is one game in Veteran and twenty-nine in Elite. Taking the first row makes a
            // cameo the story of his season, which then skews his SBV and prior tier.
            if (byPlayer.TryGetValue(rscId, out var existing)
                && (existing.GamesPlayed ?? 0) >= (candidate.GamesPlayed ?? 0))
                continue;

            byPlayer[rscId] = candidate;
        }

        return (byPlayer.Values.ToList(), warnings);
    }

    /// <summary>Extracts "S26" from titles like "S26 RSC SBV" or "RSCC S13 SBV".</summary>
    public static string? SeasonFromTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var match = Regex.Match(title, @"\bS(\d{1,3})\b", RegexOptions.IgnoreCase);
        return match.Success ? $"S{match.Groups[1].Value}" : null;
    }

    /// <summary>
    /// Test copies and duplicates sit in the same folder as the real season sheets; treating
    /// one as authoritative would overwrite a real season's figures.
    /// </summary>
    public static bool IsExcludedTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return true;
        return title.Contains("testing", StringComparison.OrdinalIgnoreCase)
            || title.Contains("copy of", StringComparison.OrdinalIgnoreCase)
            // The league publishes preseason as its own sheet alongside the season's — "S27
            // Preseason RSC SBV" next to "S27 RSC SBV". Both carry the same season in their
            // title, so both used to be read and stored under it, and whichever the folder
            // happened to list last overwrote the other. That put preseason exhibition games on
            // screen as the season's record.
            //
            // Preseason is not the season's record, so it is not read at all. What it is not is
            // a "test copy": it is real, just a different competition.
            || IsPreseasonTitle(title);
    }

    /// <summary>Its own check, so the skip can be reported for what it is.</summary>
    public static bool IsPreseasonTitle(string? title)
        => title is not null && title.Contains("preseason", StringComparison.OrdinalIgnoreCase);

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;
    private static double? ParseDouble(string raw) => double.TryParse(raw, out var v) ? v : null;
    private static int? ParseInt(string raw) => int.TryParse(raw, out var v) ? v : null;
}
