namespace GMHub.Core.Domain;

public enum FutureValuationMode
{
    Standard,
    Average,
    Specific
}

/// <summary>
/// Replicates the legacy Trade Calculator's pick-value formulas exactly (extracted from
/// its live LET() formulas), so trade values match what the league already trusts.
/// </summary>
public static class PickValuation
{
    // Round -> first-pick value. Editable per the sheet's own note if the league
    // ever wants a different round curve.
    public static readonly IReadOnlyDictionary<int, double> BaseValueByRound = new Dictionary<int, double>
    {
        [1] = 100, [2] = 70, [3] = 49, [4] = 34.3, [5] = 24, [6] = 16.8
    };

    // Cumulative picks through round r at a 28-team reference tier, rounds 1-5 only
    // (futures cap at round 5 in the legacy system).
    private static readonly int[] ReferenceCumulative = [28, 52, 76, 103, 140];
    private const int ReferenceTeamCount = 28;

    public static double PickValue(int round, int withinRoundPosition, int teamsInRound)
    {
        var baseValue = BaseValueByRound[round];
        var decay = 1 - 0.5 * (withinRoundPosition - 1) / Math.Max(1, teamsInRound - 1);
        return Math.Round(baseValue * decay, 1);
    }

    /// <summary>Futures are only valued for rounds 1-5, matching the league's own calculator.</summary>
    public const int MaxFutureRound = 5;

    public static int FutureRoundSize(int round, int teamCount)
    {
        if (round < 1 || round > MaxFutureRound)
            throw new ArgumentOutOfRangeException(nameof(round),
                $"Futures are only valued for rounds 1-{MaxFutureRound}; got {round}.");

        var teams = teamCount > 0 ? teamCount : ReferenceTeamCount;
        var endPick = (int)Math.Round(ReferenceCumulative[round - 1] * teams / (double)ReferenceTeamCount);
        var startPick = round == 1
            ? 1
            : (int)Math.Round(ReferenceCumulative[round - 2] * teams / (double)ReferenceTeamCount) + 1;
        return endPick - startPick + 1;
    }

    public static double FuturePickValue(int round, FutureValuationMode mode, int teamCount, int? specificSlot = null)
    {
        var n = FutureRoundSize(round, teamCount);
        var slot = mode switch
        {
            FutureValuationMode.Standard => (int)Math.Ceiling(n / 4.0) + 1,
            FutureValuationMode.Average => (n + 1) / 2.0,
            FutureValuationMode.Specific => specificSlot
                ?? throw new ArgumentNullException(nameof(specificSlot), "Specific mode requires a slot number."),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        var baseValue = BaseValueByRound[round];
        var decay = Math.Max(0.5, 1 - 0.5 * (slot - 1) / Math.Max(1, n - 1));
        return Math.Round(baseValue * decay, 1);
    }
}
