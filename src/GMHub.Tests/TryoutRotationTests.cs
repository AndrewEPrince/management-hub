using GMHub.Core.Domain;
using Xunit;

namespace GMHub.Tests;

public class TryoutRotationTests
{
    private static Dictionary<(int, int), int> PairCounts(RotationPlan plan)
    {
        var together = new Dictionary<(int, int), int>();
        foreach (var r in plan.Rotations)
        foreach (var team in new[] { r.Blue, r.Orange })
            for (var i = 0; i < team.Count; i++)
            for (var j = i + 1; j < team.Count; j++)
            {
                var key = (Math.Min(team[i], team[j]), Math.Max(team[i], team[j]));
                together[key] = together.GetValueOrDefault(key) + 1;
            }
        return together;
    }

    private static int[] PlayCounts(RotationPlan plan, int players)
    {
        var played = new int[players];
        foreach (var r in plan.Rotations)
            foreach (var seat in r.Blue.Concat(r.Orange))
                played[seat]++;
        return played;
    }

    // ---- six: the exhaustive case ----

    [Fact]
    public void Generate_SixPlayers_ProducesEveryDistinctSplitOnce()
    {
        var plan = TryoutRotations.Generate(6);

        Assert.Equal(TryoutRotations.ExhaustiveForSix, plan.Rotations.Count);
        Assert.Equal(1, plan.Lobbies);

        // Seat 0 is always Blue, so a split cannot recur with the colours swapped.
        var blues = plan.Rotations.Select(r => string.Join(",", r.Blue.OrderBy(x => x))).ToHashSet();
        Assert.Equal(10, blues.Count);
    }

    /// <summary>
    /// Why all ten get played: coverage is perfectly uniform. Ten rotations × two teams × three
    /// pairs is sixty pair-appearances over the fifteen possible pairs, so every pair shares a
    /// team exactly four times and is opposed exactly six. No two players are better observed
    /// together than any other two, which is what makes the resulting tally comparable.
    /// </summary>
    [Fact]
    public void Generate_SixPlayers_GivesEveryPairIdenticalExposure()
    {
        var together = PairCounts(TryoutRotations.Generate(6));

        Assert.Equal(15, together.Count);                    // C(6,2)
        Assert.All(together.Values, n => Assert.Equal(4, n));
    }

    [Fact]
    public void Generate_SixPlayers_FieldsThreeAgainstThreeWithNobodyBenchedOrDuplicated()
    {
        var plan = TryoutRotations.Generate(6);
        foreach (var r in plan.Rotations)
        {
            Assert.Equal(3, r.Blue.Count);
            Assert.Equal(3, r.Orange.Count);
            Assert.Equal(6, r.Blue.Concat(r.Orange).Distinct().Count());
        }
        Assert.All(plan.Bench.Values, b => Assert.Empty(b));
    }

    [Fact]
    public void Generate_SixPlayers_IgnoresTheRequestedRoundCount()
    {
        Assert.Equal(10, TryoutRotations.Generate(6, rounds: 3).Rotations.Count);
        Assert.Equal(10, TryoutRotations.Generate(6, rounds: 99).Rotations.Count);
    }

    // ---- lobby sizing ----

    [Theory]
    [InlineData(6, 1)]
    [InlineData(7, 1)]
    [InlineData(11, 1)]
    [InlineData(12, 2)]
    [InlineData(13, 2)]
    [InlineData(14, 2)]
    [InlineData(18, 3)]
    public void LobbiesFor_OpensASecondLobbyOnlyOnceTwelvePlayersCanFillIt(int players, int expected)
        => Assert.Equal(expected, TryoutRotations.LobbiesFor(players));

    [Theory]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void Generate_TwelvePlus_RunsTwoLobbiesPerRound(int players)
    {
        var plan = TryoutRotations.Generate(players, rounds: 8);

        Assert.Equal(2, plan.Lobbies);
        Assert.Equal(8, plan.Rounds);
        Assert.Equal(16, plan.Rotations.Count);

        foreach (var round in plan.Rotations.GroupBy(r => r.Number))
        {
            Assert.Equal([1, 2], round.Select(r => r.Lobby).OrderBy(x => x));
            // Twelve distinct people are on court in a round; nobody is in both lobbies.
            var onCourt = round.SelectMany(r => r.Blue.Concat(r.Orange)).ToList();
            Assert.Equal(12, onCourt.Distinct().Count());
        }
    }

    /// <summary>
    /// The reason lobbies are re-dealt each round rather than fixed. With fixed lobbies a win
    /// tally from one says nothing about the other and the session yields two incomparable
    /// halves, so every player has to appear in both over the course of a session.
    /// </summary>
    [Fact]
    public void Generate_FourteenPlayers_MixesEveryoneThroughBothLobbies()
    {
        var plan = TryoutRotations.Generate(14, rounds: 12);

        var lobbiesSeen = new Dictionary<int, HashSet<int>>();
        foreach (var r in plan.Rotations)
            foreach (var seat in r.Blue.Concat(r.Orange))
                (lobbiesSeen.TryGetValue(seat, out var set)
                    ? set
                    : lobbiesSeen[seat] = []).Add(r.Lobby);

        Assert.Equal(14, lobbiesSeen.Count);
        Assert.All(lobbiesSeen, kv =>
            Assert.True(kv.Value.Count == 2, $"seat {kv.Key} only ever played lobby {string.Join(",", kv.Value)}"));
    }

    // ---- fairness ----

    /// <summary>
    /// Judging someone on two rotations while their rival played six is exactly the mistake
    /// this is meant to prevent, so play time must stay level whatever the headcount.
    /// </summary>
    [Theory]
    [InlineData(7, 14)]
    [InlineData(8, 12)]
    [InlineData(9, 21)]
    [InlineData(11, 15)]
    [InlineData(12, 10)]
    [InlineData(13, 13)]
    [InlineData(14, 14)]
    public void Generate_KeepsPlayingTimeWithinOneRotation(int players, int rounds)
    {
        var played = PlayCounts(TryoutRotations.Generate(players, rounds), players);

        Assert.True(played.Max() - played.Min() <= 1,
            $"play counts spread too far: [{string.Join(", ", played)}]");
    }

    /// <summary>
    /// Every pair has to share a team at least once, and no pair may dominate.
    ///
    /// Perfect uniformity is not achievable here and is not the goal. Equal play time is the
    /// stronger constraint and deliberately wins: with nine players the six who have played
    /// least are FORCED on court each round, so the group is already determined and only the
    /// split within it can be tuned. Demanding tighter pairing balance would mean benching
    /// someone who is owed a game, which is the unfairness this whole thing exists to avoid.
    /// </summary>
    [Theory]
    [InlineData(7, 14)]
    [InlineData(9, 18)]
    [InlineData(14, 16)]
    public void Generate_SpreadsPairingsRatherThanRepeatingTheSameTrio(int players, int rounds)
    {
        var together = PairCounts(TryoutRotations.Generate(players, rounds));
        var expectedPairs = players * (players - 1) / 2;

        Assert.Equal(expectedPairs, together.Count);
        Assert.True(together.Values.Min() >= 1,
            "some pair never shared a team, so those two were never directly comparable");
        Assert.True(together.Values.Max() <= together.Values.Min() + 3,
            $"pairing spread too wide: min {together.Values.Min()}, max {together.Values.Max()}");
    }

    [Theory]
    [InlineData(7)]
    [InlineData(13)]
    public void Generate_BenchesExactlyTheLeftoversEachRound(int players)
    {
        var plan = TryoutRotations.Generate(players, rounds: 9);
        var expectedBench = players - TryoutRotations.LobbiesFor(players) * TryoutRotations.PerLobby;

        foreach (var round in plan.Rotations.GroupBy(r => r.Number))
        {
            var onCourt = round.SelectMany(r => r.Blue.Concat(r.Orange)).ToHashSet();
            var bench = plan.Bench[round.Key];

            Assert.Equal(expectedBench, bench.Count);
            Assert.Empty(onCourt.Intersect(bench));
            Assert.Equal(players, onCourt.Count + bench.Count);
        }
    }

    /// <summary>
    /// Pinned against the league's own sheet, seat-for-seat: Rinny=0, Evil Twin=1, J3=2,
    /// Majin=3, Styk=4, Thor=5. Matching their order means a GM can read the app and the sheet
    /// side by side, and it is the better ordering anyway — partners spread across the early
    /// rounds rather than the anchor sitting with seat 1 four rotations running.
    /// </summary>
    [Fact]
    public void Generate_SixPlayers_MatchesTheOrderTheLeaguesSheetUses()
    {
        var expected = new[]
        {
            new[] { 0, 1, 2 }, new[] { 0, 2, 3 }, new[] { 0, 3, 4 }, new[] { 0, 4, 5 },
            new[] { 0, 1, 3 }, new[] { 0, 2, 4 }, new[] { 0, 3, 5 },
            new[] { 0, 1, 4 }, new[] { 0, 2, 5 },
            new[] { 0, 1, 5 },
        };

        var actual = TryoutRotations.Generate(6).Rotations
            .Select(r => r.Blue.OrderBy(x => x).ToArray()).ToArray();

        Assert.Equal(expected.Select(b => string.Join(",", b)), actual.Select(b => string.Join(",", b)));
    }

    [Fact]
    public void Generate_NumbersRoundsFromOne()
        => Assert.Equal(
            Enumerable.Range(1, 10),
            TryoutRotations.Generate(6).Rotations.Select(r => r.Number));

    [Fact]
    public void Generate_RefusesTooFewPlayersRatherThanFieldingAShortTeam()
        => Assert.Throws<ArgumentOutOfRangeException>(() => TryoutRotations.Generate(5));

    [Fact]
    public void Generate_IsDeterministic()
    {
        static IEnumerable<string> Shape(RotationPlan p) => p.Rotations.Select(r =>
            $"{r.Number}/{r.Lobby}/{string.Join("|", r.Blue)}/{string.Join("|", r.Orange)}");

        Assert.Equal(
            Shape(TryoutRotations.Generate(13, rounds: 12)),
            Shape(TryoutRotations.Generate(13, rounds: 12)));
    }
}
