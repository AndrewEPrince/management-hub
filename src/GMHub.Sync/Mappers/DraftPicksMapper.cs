using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record CurrentPick(
    Tier Tier, int Round, int OverallNumber, int WithinRoundPosition,
    string? OriginGm, string? OwnerGm, string? OwnerFranchise, string? KeeperNote);

public sealed record FuturePick(
    Tier Tier, int Round, string? OwnerGm, string? OriginGm, string? OwnerPrefix, string? OriginPrefix);

/// <summary>
/// Parses the Draft Board's own Picks tab — the authoritative current-season pick inventory.
/// Header: Tier | Round # | Pick # | Pck/Rd | Pick Origin | Pick Owner | Franchise | Keeper?
/// Unlike the Franchise Hub's mirror, this carries the owning FRANCHISE alongside the GM
/// names, so ownership doesn't depend on resolving a GM name.
/// Columns are located by header name; the tab also carries an unrelated tier table further
/// right, which is ignored here.
/// </summary>
public static class DraftPicksMapper
{
    public static (IReadOnlyList<CurrentPick> Picks, IReadOnlyList<string> Warnings) ParseCurrent(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        var tierCol = Find(header, "Tier");
        var roundCol = Find(header, "Round #", "Round");
        var pickCol = Find(header, "Pick #", "Pick");
        var perRoundCol = Find(header, "Pck/Rd", "Pick/Rd");
        var originCol = Find(header, "Pick Origin");
        var ownerCol = Find(header, "Pick Owner");
        var franchiseCol = Find(header, "Franchise");
        var keeperCol = Find(header, "Keeper?", "Keeper");

        if (tierCol is null || roundCol is null || pickCol is null)
        {
            warnings.Add($"Picks tab: missing Tier/Round/Pick columns (header: {string.Join(" | ", header.Take(10))}) — skipped.");
            return ([], warnings);
        }

        var picks = new List<CurrentPick>();
        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            var tierRaw = Cell(line, tierCol.Value);
            if (string.IsNullOrWhiteSpace(tierRaw)) continue;
            if (!Tiers.TryParse(tierRaw, out var tier)) continue; // the tier table to the right lands here too

            if (!int.TryParse(Cell(line, roundCol.Value), out var round) ||
                !int.TryParse(Cell(line, pickCol.Value), out var overall))
                continue;

            var withinRound = perRoundCol is not null && int.TryParse(Cell(line, perRoundCol.Value), out var wr)
                ? wr : overall;

            picks.Add(new CurrentPick(
                tier, round, overall, withinRound,
                OriginGm: Nullify(originCol is null ? null : Cell(line, originCol.Value)),
                OwnerGm: Nullify(ownerCol is null ? null : Cell(line, ownerCol.Value)),
                OwnerFranchise: Nullify(franchiseCol is null ? null : Cell(line, franchiseCol.Value)),
                KeeperNote: Nullify(keeperCol is null ? null : Cell(line, keeperCol.Value))));
        }

        return (picks, warnings);
    }

    /// <summary>
    /// Parses the Futures tab: Tier | Pick Owner | Origin | Round | Owner_GM | Origin_GM.
    /// Owner/Origin are franchise PREFIXES (COS, D20, TKC); the GM columns are carried too so
    /// ownership can be resolved by whichever identity is known.
    /// </summary>
    public static (IReadOnlyList<FuturePick> Futures, IReadOnlyList<string> Warnings) ParseFutures(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var warnings = new List<string>();
        if (grid.Count < 2) return ([], warnings);

        var header = grid[0];
        var tierCol = Find(header, "Tier");
        var ownerCol = Find(header, "Pick Owner", "Owner");
        var originCol = Find(header, "Origin");
        var roundCol = Find(header, "Round");
        var ownerGmCol = Find(header, "Owner_GM", "Owner GM");
        var originGmCol = Find(header, "Origin_GM", "Origin GM");

        if (tierCol is null || roundCol is null)
        {
            warnings.Add($"Futures tab: missing Tier/Round columns (header: {string.Join(" | ", header.Take(8))}) — skipped.");
            return ([], warnings);
        }

        var futures = new List<FuturePick>();
        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            if (!Tiers.TryParse(Cell(line, tierCol.Value), out var tier)) continue;
            if (!int.TryParse(Cell(line, roundCol.Value), out var round)) continue;

            futures.Add(new FuturePick(
                tier, round,
                OwnerGm: Nullify(ownerGmCol is null ? null : Cell(line, ownerGmCol.Value)),
                OriginGm: Nullify(originGmCol is null ? null : Cell(line, originGmCol.Value)),
                OwnerPrefix: Nullify(ownerCol is null ? null : Cell(line, ownerCol.Value)),
                OriginPrefix: Nullify(originCol is null ? null : Cell(line, originCol.Value))));
        }

        return (futures, warnings);
    }

    private static int? Find(IReadOnlyList<string> header, params string[] names)
    {
        for (var i = 0; i < header.Count; i++)
            if (names.Any(n => string.Equals(header[i].Trim(), n, StringComparison.OrdinalIgnoreCase)))
                return i;
        return null;
    }

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;
    private static string? Nullify(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
