using GMHub.Data.Repositories;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// A scout's number is weighed against how that scout usually rates. These tests pin the
/// behaviour the idea was described by: a rare high mark from a stingy scout counts for more
/// than the same mark from a generous one, and can leave the scale entirely.
/// </summary>
public class ScoutTendenciesTests
{
    private const int Possession = 0;
    private const int Defence = 1;
    private static long _entry;

    /// <summary>One sheet per rating, each for a different player, in one category.</summary>
    private static IEnumerable<ScoutSheet> Rates(string scout, int category, params int[] ratings)
        => ratings.Select(r =>
        {
            var s = new ScoutSheet { EntryId = ++_entry, Scout = scout };
            if (category == Possession) s.Possession = r; else s.DefRotations = r;
            return s;
        });

    /// <summary>Fifteen ratings clustered low: mostly 3s, a few 2s and 4s.</summary>
    private static readonly int[] Stingy = [3, 3, 3, 3, 3, 3, 3, 2, 2, 2, 4, 4, 4, 3, 3];

    /// <summary>Fifteen ratings clustered high: mostly 8s, a few 7s and 9s.</summary>
    private static readonly int[] Generous = [8, 8, 8, 8, 8, 8, 8, 7, 7, 7, 9, 9, 9, 8, 8];

    private static ScoutTendencies Of(params IEnumerable<ScoutSheet>[] groups)
        => new(groups.SelectMany(g => g), LonglistRepository.Categories.Length);

    [Fact]
    public void AHighMarkFromAStingyScoutCountsForMoreThanTheSameMarkFromAGenerousOne()
    {
        var t = Of(Rates("Stingy", Possession, Stingy), Rates("Generous", Possession, Generous));

        Assert.True(t.Adjust("Stingy", Possession, 9) > t.Adjust("Generous", Possession, 9));
    }

    /// <summary>The example the feature was asked for with: a scout who mostly gives 3s
    /// awarding a top mark should land above the top of the scale.</summary>
    [Fact]
    public void ARareHighMarkCanCountAsMoreThanTen()
    {
        var t = Of(Rates("Stingy", Possession, Stingy), Rates("Generous", Possession, Generous));

        Assert.True(t.Adjust("Stingy", Possession, 10) > 10);
    }

    [Fact]
    public void ARareLowMarkFromAGenerousScoutCanCountAsLessThanOne()
    {
        var t = Of(Rates("Stingy", Possession, Stingy), Rates("Generous", Possession, Generous));

        Assert.True(t.Adjust("Generous", Possession, 2) < 1);
    }

    /// <summary>Each scout's own usual maps onto everyone's usual — that is what puts two
    /// scouts with different habits on one scale.</summary>
    [Fact]
    public void AScoutsUsualMarkLandsOnTheSharedAverage()
    {
        var t = Of(Rates("Stingy", Possession, Stingy), Rates("Generous", Possession, Generous));

        // Stingy averages 3, Generous averages 8; all thirty ratings average 5.5.
        Assert.Equal(5.5, t.Adjust("Stingy", Possession, 3), 6);
        Assert.Equal(5.5, t.Adjust("Generous", Possession, 8), 6);
    }

    [Fact]
    public void WithOnlyOneScout_EveryRatingComesBackAsTyped()
    {
        var t = Of(Rates("Solo", Possession, Stingy));

        Assert.True(t.Any);
        for (var r = 1; r <= 10; r++) Assert.Equal(r, t.Adjust("Solo", Possession, r), 6);
    }

    /// <summary>There is no waiting period. Two ratings that differ are already a usual and a
    /// spread, so a brand-new scout is adjusted from their second player.</summary>
    [Fact]
    public void AdjustingStartsAsSoonAsAScoutsRatingsDiffer()
    {
        var t = Of(Rates("New", Possession, 3, 4), Rates("Generous", Possession, Generous));

        Assert.Contains("New", t.AdjustedScouts);
        Assert.True(t.Adjust("New", Possession, 9) > 9);
    }

    /// <summary>One rating is not a habit: there is nothing yet to call usual or unusual.</summary>
    [Fact]
    public void AScoutsVeryFirstRatingCountsAsTyped()
    {
        var t = Of(Rates("New", Possession, 9), Rates("Generous", Possession, Generous));

        Assert.Equal(9, t.Adjust("New", Possession, 9));
        Assert.DoesNotContain("New", t.AdjustedScouts);
    }

    /// <summary>Someone can be harsh on defence and generous on possession. History in one
    /// category says nothing about the other.</summary>
    [Fact]
    public void TendenciesAreKeptPerCategory()
    {
        var t = Of(
            Rates("Mixed", Possession, Generous),
            Rates("Mixed", Defence, 3),                          // one rating: no habit here yet
            Rates("Other", Possession, Stingy),
            Rates("Other", Defence, Generous));

        Assert.NotEqual(9, t.Adjust("Mixed", Possession, 9));
        Assert.Equal(9, t.Adjust("Mixed", Defence, 9));
    }

    /// <summary>A scout who has given the identical number every time has no spread, so
    /// there is nothing to measure "unusual" against — and no dividing by zero.</summary>
    [Fact]
    public void AScoutWhoAlwaysGivesTheSameNumberCountsAsTyped()
    {
        var t = Of(Rates("Flat", Possession, Enumerable.Repeat(5, 15).ToArray()),
                   Rates("Generous", Possession, Generous));

        Assert.Equal(9, t.Adjust("Flat", Possession, 9));
        Assert.False(double.IsNaN(t.Adjust("Flat", Possession, 5)));
    }

    [Fact]
    public void WithNoRatingsAtAll_NothingIsAdjusted()
    {
        var t = Of();

        Assert.False(t.Any);
        Assert.Equal(7, t.Adjust("Anyone", Possession, 7));
    }

    /// <summary>The order the feature was described in: adjust each scout's number first,
    /// THEN average the scouts — an adjusted 3 and an adjusted 5 make a 4.</summary>
    [Fact]
    public void APlayersScoreAveragesTheAdjustedRatings_NotTheTypedOnes()
    {
        var history = Rates("Stingy", Possession, Stingy).Concat(Rates("Generous", Possession, Generous)).ToList();
        var sheets = new List<ScoutSheet>
        {
            new() { EntryId = -1, Scout = "Stingy", Possession = 6 },
            new() { EntryId = -1, Scout = "Generous", Possession = 6 },
        };
        var t = new ScoutTendencies(history.Concat(sheets), LonglistRepository.Categories.Length);
        var entry = new LonglistEntry { Sheets = sheets, Tendencies = t };

        var expected = (t.Adjust("Stingy", Possession, 6) + t.Adjust("Generous", Possession, 6)) / 2;
        Assert.Equal(expected, entry.AdjustedScores[Possession]!.Value, 6);
        Assert.Equal(6.0, entry.Scores[Possession]);              // the typed average is untouched
        Assert.NotEqual(6.0, entry.AdjustedScores[Possession]!.Value, 3);
    }
}
