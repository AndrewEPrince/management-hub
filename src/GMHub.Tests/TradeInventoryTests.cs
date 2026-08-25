using GMHub.Core.Domain;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Properties of the league's value curve. The concrete value fixtures live in
/// <see cref="PickValuationTests"/>, where every expected number was read out of the live
/// Trade Calculator rather than computed by hand.
/// </summary>
public class TradeInventoryTests
{
    [Fact]
    public void FirstPickOfARound_IsWorthTheFullBaseRegardlessOfTierSize()
    {
        // "A 1st overall in Master is equivalent to a 1st overall in Contender."
        Assert.Equal(100.0, PickValuation.PickValue(1, 1, 24));
        Assert.Equal(100.0, PickValuation.PickValue(1, 1, 12));
        Assert.Equal(100.0, PickValuation.PickValue(1, 1, 8));
    }

    [Fact]
    public void WithinARound_ValueFallsWithPosition_DownToHalfTheBase()
    {
        var first = PickValuation.PickValue(1, 1, 24);
        var middle = PickValuation.PickValue(1, 12, 24);
        var last = PickValuation.PickValue(1, 24, 24);

        Assert.True(first > middle && middle > last);
        // The curve bottoms out at half the round's base value, never lower.
        Assert.Equal(50.0, last, 1);
    }

    [Fact]
    public void BaseValuePerRound_DecreasesEveryRound()
    {
        var bases = Enumerable.Range(1, 6).Select(r => PickValuation.BaseValueByRound[r]).ToList();
        Assert.Equal(bases.OrderByDescending(v => v), bases);
    }

    [Fact]
    public void RoundValueRangesOverlap_SoTheWorstEarlyPickCanTrailTheBestLatePick()
    {
        // Not a defect: round 1 spans 100 -> 50 and round 2 spans 70 -> 35, so the last
        // pick of round 1 really is worth less than the first pick of round 2. Asserted so
        // nobody "fixes" the curve into strict round separation.
        var worstRound1 = PickValuation.PickValue(1, 24, 24);
        var bestRound2 = PickValuation.PickValue(2, 1, 24);
        Assert.True(worstRound1 < bestRound2);
    }

    [Fact]
    public void FutureStandardMode_UsesTheFirstPickAfterTheTopQuarter()
    {
        // The sheet's note: "Standard uses the first pick after the top quarter."
        var n = PickValuation.FutureRoundSize(1, teamCount: 24);
        var expectedSlot = (int)Math.Ceiling(n / 4.0) + 1;
        Assert.Equal(
            PickValuation.PickValue(1, expectedSlot, n),
            PickValuation.FuturePickValue(1, FutureValuationMode.Standard, teamCount: 24));
    }

    [Fact]
    public void FutureAverageMode_UsesTheMidpoint()
    {
        var n = PickValuation.FutureRoundSize(2, teamCount: 24);
        var expected = PickValuation.BaseValueByRound[2]
            * Math.Max(0.5, 1 - 0.5 * ((n + 1) / 2.0 - 1) / Math.Max(1, n - 1));
        Assert.Equal(Math.Round(expected, 1),
            PickValuation.FuturePickValue(2, FutureValuationMode.Average, teamCount: 24), 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(7)]
    public void FuturesOutsideRoundsOneToFive_AreRejectedClearly(int round)
    {
        // Round 6+ futures would otherwise index past the reference table and crash.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PickValuation.FuturePickValue(round, FutureValuationMode.Standard, teamCount: 24));
    }
}
