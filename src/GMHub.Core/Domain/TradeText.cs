namespace GMHub.Core.Domain;

public sealed record TradePickItem(Tier Tier, int Round, int OverallNumber);

public sealed record TradePlayerItem(string PlayerName, string? DiscordId, string DestinationTeam);

public sealed record TradeFutureItem(string OriginatingGm, string Season, Tier Tier, int Round);

/// <summary>One side of a trade: everything the named franchise receives.</summary>
public sealed record TradeSide(
    string ReceivingGm,
    IReadOnlyList<TradePickItem> Picks,
    IReadOnlyList<TradePlayerItem> Players,
    IReadOnlyList<TradeFutureItem> Futures);

/// <summary>
/// Builds the message the trade committee acts on. The league's own spreadsheet formula for
/// this is known-broken, so the format here follows the two hand-written examples supplied
/// as ground truth:
///
///   dyl receives:
///   1st Round Challenger (13)
///   4th Round Master (76)
///   4th Round Prospect (68)
///   Astro Rikow! &lt;@491861366001369109&gt; to Aetherborn
///   ThatHomieGage's S28 2nd Round Veteran
///   ---
///   ThatHomieGage receives:
///   ...
///
/// Rules: per side, current picks then players then futures; picks sort by round ascending
/// then tier HIGHEST first within a round; futures carry no overall number.
/// </summary>
public static class TradeText
{
    public const string Separator = "---";

    public static string Build(TradeSide sideA, TradeSide sideB)
        => $"{RenderSide(sideA)}\n{Separator}\n{RenderSide(sideB)}";

    public static string RenderSide(TradeSide side)
    {
        var lines = new List<string> { $"{side.ReceivingGm} receives:" };

        // Round ascending, then highest tier first — verified against the examples, where
        // round 4 lists Master before Prospect and round 1 lists Elite, Prospect, Contender.
        foreach (var p in side.Picks.OrderBy(p => p.Round).ThenBy(p => (int)p.Tier))
            lines.Add($"{Ordinal(p.Round)} Round {p.Tier} ({p.OverallNumber})");

        // Mention first so the message pings the player in Discord, with the name in
        // brackets so it stays readable to anyone reading the log later. Falls back to the
        // bare name when we have no Discord ID, rather than emitting an empty "<@>".
        // No required order; basket order is preserved so it stays predictable.
        foreach (var pl in side.Players)
        {
            lines.Add(string.IsNullOrWhiteSpace(pl.DiscordId)
                ? $"{pl.PlayerName} to {pl.DestinationTeam}"
                : $"<@{pl.DiscordId}> ({pl.PlayerName}) to {pl.DestinationTeam}");
        }

        // Grouped by the franchise the pick originally belongs to, then highest tier, then
        // round — the single available example shows Veteran before Challenger, and round 1
        // before round 2 within Challenger.
        foreach (var f in side.Futures
            .OrderBy(f => f.OriginatingGm, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => (int)f.Tier)
            .ThenBy(f => f.Round))
        {
            lines.Add($"{f.OriginatingGm}'s {f.Season} {Ordinal(f.Round)} Round {f.Tier}");
        }

        return string.Join("\n", lines);
    }

    /// <summary>1st, 2nd, 3rd, 4th … including the 11th/12th/13th exceptions.</summary>
    public static string Ordinal(int n)
    {
        var suffix = (n % 100) is 11 or 12 or 13
            ? "th"
            : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"{n}{suffix}";
    }
}
