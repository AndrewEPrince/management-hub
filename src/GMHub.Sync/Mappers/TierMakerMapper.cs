using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

public sealed record TierMakerPlayer(
    string RscId, string PlayerName, double? BaseMmr, double? EffectiveMmr, Tier? Tier,
    int? KeeperRound, int? CountRound);

/// <summary>
/// Parses the Tier Maker sheet's main tab, which holds two independent blocks side by side:
///   A–G  RSC ID | Player Name | Base MMR | Effective MMR | Tier | Count | Keeper
///   I–L  Tier | Teams | Min FA/Team | Ideal Δ
/// The right block is the tier definition table (team counts per tier).
///
/// KEEPER vs COUNT — do not "simplify" this to Count.
/// "Count" is purely positional: in a 32-team tier the top 32 players by MMR are count 1,
/// the next 32 are count 2, and so on. "Keeper" is the requirement the league actually
/// enforces — picking a player up costs a pick from their KEEPER round. The two differ
/// because MMR ties straddle count boundaries: when the last few players of one count-round
/// share an MMR with the first few of the next, they're all given the stricter (earlier)
/// keeper round so the requirement is fair. That makes round-1 keeper status extend further
/// down the list than Count alone would, which is why Keeper == Count - 1 for a minority of
/// players (98 of 1112 at the time of writing) and equal for the rest.
/// </summary>
public static class TierMakerMapper
{
    private const int TierBlockStart = 8; // column I

    public static (IReadOnlyList<TierMakerPlayer> Players, IReadOnlyList<TierDef> Tiers, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var players = new List<TierMakerPlayer>();
        var tiers = new List<TierDef>();
        var warnings = new List<string>();
        var seenPlayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenTiers = new HashSet<Tier>();

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];

            // --- left block: players ---
            var rscId = Cell(line, 0).Trim();
            var name = Cell(line, 1).Trim();
            if (!string.IsNullOrWhiteSpace(rscId) && !string.IsNullOrWhiteSpace(name))
            {
                if (!seenPlayers.Add(rscId))
                {
                    warnings.Add($"Tier Maker row {row + 1}: duplicate RSC ID '{rscId}' ({name}) — kept the first.");
                }
                else
                {
                    players.Add(new TierMakerPlayer(
                        RscId: rscId,
                        PlayerName: name,
                        BaseMmr: ParseDouble(Cell(line, 2)),
                        EffectiveMmr: ParseDouble(Cell(line, 3)),
                        Tier: Tiers_TryParse(Cell(line, 4)),
                        // Column 6 = "Keeper", not column 5 = "Count". See the class comment.
                        KeeperRound: ParseInt(Cell(line, 6)) is > 0 and var k ? k : null,
                        // Count is carried only so the tier hub can show both side by side the
                        // way the league's own sheet does. Nothing is ever enforced off it.
                        CountRound: ParseInt(Cell(line, 5)) is > 0 and var c ? c : null));
                }
            }

            // --- right block: tier definitions ---
            var tierName = Cell(line, TierBlockStart).Trim();
            if (!string.IsNullOrWhiteSpace(tierName))
            {
                if (Core.Domain.Tiers.TryParse(tierName, out var tier))
                {
                    if (seenTiers.Add(tier))
                        tiers.Add(new TierDef(tier, ParseInt(Cell(line, TierBlockStart + 1)), null, null));
                }
                else if (!tierName.Equals("Totals", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add($"Tier Maker row {row + 1}: unrecognized tier '{tierName}' in the tier table — skipped.");
                }
            }
        }

        return (players, tiers, warnings);
    }

    private static Tier? Tiers_TryParse(string raw)
        => Core.Domain.Tiers.TryParse(raw, out var t) ? t : null;

    private static string Cell(IReadOnlyList<string> row, int col) => col < row.Count ? row[col] : string.Empty;
    private static double? ParseDouble(string raw) => double.TryParse(raw, out var v) ? v : null;
    private static int? ParseInt(string raw) => int.TryParse(raw, out var v) ? v : null;
}
