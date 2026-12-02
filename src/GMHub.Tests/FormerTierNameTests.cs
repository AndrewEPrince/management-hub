using GMHub.Core.Domain;
using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Through S12 the league's fourth and fifth tiers were "Major" and "Minor". Not knowing those
/// names lost every stat row in both tiers for seven seasons — the sheet read cleanly and the
/// rows were skipped one by one, so nothing ever reported it.
/// </summary>
public class FormerTierNameTests
{
    [Theory]
    [InlineData("Major", Tier.Veteran)]
    [InlineData("Minor", Tier.Rival)]
    [InlineData("major", Tier.Veteran)]
    [InlineData(" Minor ", Tier.Rival)]
    public void TheOldNamesAreTheTiersTheyBecame(string name, Tier expected)
    {
        Assert.True(Tiers.TryParse(name, out var tier));
        Assert.Equal(expected, tier);
    }

    [Fact]
    public void ANameThatWasNeverATierIsStillRefused()
    {
        Assert.False(Tiers.TryParse("Platinum", out _));
    }

    /// <summary>The failure as it actually happened: a player in Major simply was not there.</summary>
    [Fact]
    public void AStatRowInAnOldTierIsKept_NotSkipped()
    {
        string[][] grid =
        [
            ["Tier", "RSC ID", "Name", "Team", "GP", "W", "L"],
            ["Elite", "RSC000060", "Andrew.", "Missiles", "52", "20", "32"],
            ["Major", "RSC002231", "Andrew", "Somewhere", "32", "16", "16"],
            ["Minor", "RSC000999", "Third", "Elsewhere", "30", "15", "15"],
        ];

        var (rows, _) = PlayerStatsMapper.Parse(grid);

        Assert.Equal(3, rows.Count);
        Assert.Equal(Tier.Veteran, rows.Single(r => r.RscId == "RSC002231").Tier);
        Assert.Equal(Tier.Rival, rows.Single(r => r.RscId == "RSC000999").Tier);
    }
}
