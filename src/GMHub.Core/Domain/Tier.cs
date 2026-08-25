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

    public static bool TryParse(string name, out Tier tier)
        => Enum.TryParse(name.Trim(), ignoreCase: true, out tier) && Ordered.Contains(tier);
}
