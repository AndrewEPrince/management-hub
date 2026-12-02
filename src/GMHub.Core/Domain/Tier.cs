namespace GMHub.Core.Domain;

public enum Tier
{
    Legend = 0,
    Premier = 1,
    Master = 2,
    Elite = 3,
    Veteran = 4,
    Rival = 5,
    Challenger = 6,
    Prospect = 7,
    Contender = 8,
    Amateur = 9
}

public static class Tiers
{
    // Highest to lowest, matching the league's own ordering.
    public static readonly IReadOnlyList<Tier> Ordered =
    [
        Tier.Legend, Tier.Premier, Tier.Master, Tier.Elite, Tier.Veteran,
        Tier.Rival, Tier.Challenger, Tier.Prospect, Tier.Contender, Tier.Amateur
    ];

    /// <summary>
    /// Names the league used before it renamed two tiers. Through S12 the tiers between Elite
    /// and Challenger were "Major" and "Minor"; from S13 the same two slots are Veteran and
    /// Rival (the S12 and S13 standings each hold 32 teams in both, one pair replacing the
    /// other).
    ///
    /// Without these, every sheet from S6–S12 read fine and then silently lost a quarter of
    /// its players: a row whose tier did not parse was skipped, so anyone who spent those
    /// seasons in Major or Minor had no stats for them at all, and about 300 players a season
    /// went missing.
    /// </summary>
    private static readonly Dictionary<string, Tier> FormerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Major"] = Tier.Veteran,
        ["Minor"] = Tier.Rival,
    };

    public static bool TryParse(string name, out Tier tier)
    {
        name = name.Trim();
        if (FormerNames.TryGetValue(name, out tier)) return true;
        return Enum.TryParse(name, ignoreCase: true, out tier) && Ordered.Contains(tier);
    }
}
