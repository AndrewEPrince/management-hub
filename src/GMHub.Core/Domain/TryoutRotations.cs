namespace GMHub.Core.Domain;

/// <param name="Number">The round. Every lobby plays its rotation with this number at the same time.</param>
/// <param name="Lobby">1-based. A session with enough players runs more than one lobby in parallel.</param>
/// <param name="Blue">Seat numbers on Blue.</param>
/// <param name="Orange">Seat numbers on Orange.</param>
public sealed record Rotation(
    int Number, int Lobby, IReadOnlyList<int> Blue, IReadOnlyList<int> Orange);

/// <param name="Rotations">Every lobby's rotation, ordered by round then lobby.</param>
/// <param name="Bench">Seats sitting out, per round number.</param>
public sealed record RotationPlan(
    IReadOnlyList<Rotation> Rotations, IReadOnlyDictionary<int, IReadOnlyList<int>> Bench)
{
    public int Lobbies => Rotations.Count == 0 ? 0 : Rotations.Max(r => r.Lobby);
    public int Rounds => Rotations.Count == 0 ? 0 : Rotations.Max(r => r.Number);
}

/// <summary>
/// Deals the rotations for a tryout, for six through fourteen-odd players.
///
/// SIX PLAYERS is the case the league's own sheet uses and it has an exact answer: there are
/// ten distinct ways to split six into two teams of three, and playing all ten gives perfectly
/// uniform coverage — every pair is on the SAME team exactly four times and OPPOSITE exactly
/// six. No pair is better observed than any other, which is what makes the ten comparable. So
/// for six the generator produces precisely those ten, in the order the sheet lays them out.
///
/// SEVEN OR MORE cannot be exhaustive — seven players already give seventy distinct rotations
/// once the bench is counted, a season of scrims rather than an evening. Beyond six the
/// generator deals a requested number of rounds greedily, keeping two things level: how much
/// each player has played, and how often any given pair has already shared a team.
///
/// TWELVE OR MORE runs TWO LOBBIES at once, because twelve people waiting on one lobby is a
/// tryout that never finishes. The important part is that lobby membership is decided per
/// round rather than fixed for the session: if the lobbies were fixed, a win tally from one
/// would say nothing about the other, and the whole session would produce two incomparable
/// halves. Re-dealing every round mixes everyone through both lobbies, so one tally still
/// means something across the whole group.
/// </summary>
public static class TryoutRotations
{
    public const int PerLobby = 6;
    public const int MinPlayers = PerLobby;

    /// <summary>Ten for six players — every distinct split. See the class comment.</summary>
    public const int ExhaustiveForSix = 10;

    /// <summary>How many lobbies a given headcount supports running side by side.</summary>
    public static int LobbiesFor(int playerCount) => Math.Max(1, playerCount / PerLobby);

    /// <param name="rounds">
    /// Ignored for exactly six players, where the complete set of ten is the point rather than
    /// a length someone picked.
    /// </param>
    public static RotationPlan Generate(int playerCount, int rounds = 10)
    {
        if (playerCount < MinPlayers)
            throw new ArgumentOutOfRangeException(nameof(playerCount),
                $"A tryout needs at least {MinPlayers} players to field two teams of three.");

        return playerCount == MinPlayers ? Exhaustive() : Balanced(playerCount, Math.Max(1, rounds));
    }

    /// <summary>
    /// All ten splits of six. Seat 0 is fixed on Blue so each split appears once rather than
    /// twice with the colours swapped, and the other five seats supply every pair.
    ///
    /// The ORDER matches the league's own sheet, and it is not arbitrary: the pairs joining
    /// seat 0 are taken by increasing gap — (1,2)(2,3)(3,4)(4,5), then (1,3)(2,4)(3,5), then
    /// (1,4)(2,5), then (1,5). That spreads partners across the early rounds, where a naive
    /// nested loop would put seat 1 alongside the anchor for the first four rotations running.
    /// A session abandoned halfway is still balanced this way, which matters because sessions
    /// routinely are — eight of the reference session's ten were never played.
    /// </summary>
    private static RotationPlan Exhaustive()
    {
        var rotations = new List<Rotation>(ExhaustiveForSix);
        var others = new[] { 1, 2, 3, 4, 5 };
        var n = 0;

        for (var gap = 1; gap < others.Length; gap++)
        for (var i = 0; i + gap < others.Length; i++)
        {
            var a = others[i];
            var b = others[i + gap];
            var blue = new[] { 0, a, b };
            var orange = others.Where(s => s != a && s != b).ToArray();
            rotations.Add(new Rotation(++n, 1, blue, orange));
        }

        var bench = rotations.ToDictionary(
            r => r.Number, _ => (IReadOnlyList<int>)Array.Empty<int>());
        return new RotationPlan(rotations, bench);
    }

    private static RotationPlan Balanced(int playerCount, int rounds)
    {
        var lobbies = LobbiesFor(playerCount);
        var onCourtCount = lobbies * PerLobby;

        var seats = Enumerable.Range(0, playerCount).ToArray();
        var played = new int[playerCount];
        var together = new int[playerCount, playerCount];

        var rotations = new List<Rotation>(rounds * lobbies);
        var bench = new Dictionary<int, IReadOnlyList<int>>(rounds);

        for (var round = 1; round <= rounds; round++)
        {
            // Least-played first, ties by seat, so the deal is deterministic and pinnable.
            var onCourt = seats.OrderBy(s => played[s]).ThenBy(s => s).Take(onCourtCount).ToArray();
            bench[round] = seats.Except(onCourt).OrderBy(s => s).ToArray();

            // Deal into lobbies first — six at a time, taking whoever has shared a team least
            // with those already placed, so the same clique doesn't ride the same lobby.
            var pool = onCourt.ToList();
            for (var lobby = 1; lobby <= lobbies; lobby++)
            {
                var group = TakeGroup(pool, together);
                var (blue, orange) = BestSplit(group, together);

                foreach (var s in group) played[s]++;
                Record(together, blue);
                Record(together, orange);

                rotations.Add(new Rotation(round, lobby, blue, orange));
            }
        }

        return new RotationPlan(rotations, bench);
    }

    /// <summary>Pulls six players out of the pool, preferring people who've mixed least.</summary>
    private static int[] TakeGroup(List<int> pool, int[,] together)
    {
        var group = new List<int> { pool[0] };
        pool.RemoveAt(0);

        while (group.Count < PerLobby)
        {
            var best = pool[0];
            var bestCost = int.MaxValue;
            foreach (var candidate in pool)
            {
                var cost = group.Sum(g => together[g, candidate]);
                if (cost >= bestCost) continue;
                bestCost = cost;
                best = candidate;
            }
            group.Add(best);
            pool.Remove(best);
        }

        return [.. group];
    }

    /// <summary>
    /// Of the ten ways to split these six, the one whose two teams have been together least.
    /// </summary>
    private static (int[] Blue, int[] Orange) BestSplit(int[] group, int[,] together)
    {
        var anchor = group[0];
        var rest = group.Skip(1).ToArray();

        int[] bestBlue = [anchor, rest[0], rest[1]];
        var bestCost = int.MaxValue;

        for (var i = 0; i < rest.Length; i++)
        for (var j = i + 1; j < rest.Length; j++)
        {
            var blue = new[] { anchor, rest[i], rest[j] };
            var orange = rest.Where(s => s != rest[i] && s != rest[j]).ToArray();
            var cost = PairCost(together, blue) + PairCost(together, orange);
            if (cost >= bestCost) continue;
            bestCost = cost;
            bestBlue = blue;
        }

        var chosenOrange = group.Except(bestBlue).OrderBy(s => s).ToArray();
        return (bestBlue, chosenOrange);
    }

    private static int PairCost(int[,] together, IReadOnlyList<int> team)
    {
        var cost = 0;
        for (var i = 0; i < team.Count; i++)
        for (var j = i + 1; j < team.Count; j++)
            cost += together[team[i], team[j]];
        return cost;
    }

    private static void Record(int[,] together, IReadOnlyList<int> team)
    {
        for (var i = 0; i < team.Count; i++)
        for (var j = i + 1; j < team.Count; j++)
        {
            together[team[i], team[j]]++;
            together[team[j], team[i]]++;
        }
    }
}
