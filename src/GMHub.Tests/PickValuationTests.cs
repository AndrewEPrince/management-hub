using GMHub.Core.Domain;
using Xunit;

namespace GMHub.Tests;

// Fixtures below are the live Trade Calculator's actual computed values, captured
// mid-session for Contender (N=12 teams) and Prospect (N=20 teams) — team counts
// back-derived from the sheet's own round-1 values, then confirmed exactly against
// its round-2/round-3 values too. These are regression tests against real data,
// not just the formula checking itself.
public class PickValuationTests
{
    [Theory]
    [InlineData(1, 12, 12, 50.0)]
    [InlineData(2, 5, 12, 57.3)]
    [InlineData(3, 8, 12, 33.4)]
    [InlineData(1, 13, 20, 68.4)]
    [InlineData(2, 8, 20, 57.1)]
    [InlineData(3, 6, 20, 42.6)]
    public void PickValue_MatchesLiveSheet(int round, int position, int teamsInRound, double expected)
    {
        var actual = PickValuation.PickValue(round, position, teamsInRound);
        Assert.Equal(expected, actual, 1);
    }

    [Fact]
    public void PickValue_FirstPickOfRound_IsTierAgnostic()
    {
        // Position 1 always scores the full base value regardless of how many teams
        // are in the tier — "a 1st overall in Master equals a 1st overall in Contender."
        Assert.Equal(100.0, PickValuation.PickValue(1, 1, 12));
        Assert.Equal(100.0, PickValuation.PickValue(1, 1, 30));
    }

    [Theory]
    [InlineData(25, 8)]  // ceil(25/4)+1 = 7+1 = 8, matching the "first pick after top quarter" note
    [InlineData(12, 4)]  // ceil(12/4)+1 = 3+1 = 4
    public void StandardFutureSlot_IsFirstPickAfterTopQuarter(int n, int expectedSlot)
    {
        var value = PickValuation.FuturePickValue(1, FutureValuationMode.Standard, teamCount: n);
        var expectedValue = PickValuation.PickValue(1, expectedSlot, n);
        Assert.Equal(expectedValue, value);
    }

    [Fact]
    public void AverageFutureSlot_IsTrueMidpoint()
    {
        var value = PickValuation.FuturePickValue(1, FutureValuationMode.Average, teamCount: 25);
        // (25+1)/2 = 13
        Assert.Equal(PickValuation.PickValue(1, 13, 25), value);
    }

    [Fact]
    public void FutureValue_NeverDropsBelowHalfOfBase()
    {
        var value = PickValuation.FuturePickValue(1, FutureValuationMode.Specific, teamCount: 100, specificSlot: 1000);
        Assert.True(value >= 50.0);
    }
}
