using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

public class TryoutRepositoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"gmhub-tryout-{Guid.NewGuid():N}.db");
    private readonly SqliteConnection _db;

    public TryoutRepositoryTests()
    {
        DbInitializer.Initialize($"Data Source={_path}");
        _db = new SqliteConnection($"Data Source={_path}");
        _db.Open();
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { /* the temp file can wait for the OS */ }
    }

    private long NewSession(params string[] names)
    {
        var id = TryoutRepository.CreateSession(_db, "Tyrants of the Sea", "S28 Rival", null, "Rival", "2026-08-24");
        foreach (var n in names) TryoutRepository.AddParticipant(_db, id, n, null);
        TryoutRepository.Regenerate(_db, id);
        return id;
    }

    private static readonly string[] RealSix =
        ["Rinny", "Evil Twin", "J3", "Majin", "Styk", "Thor"];

    [Fact]
    public void Regenerate_SixPlayers_DealsTheCompleteTenRotationSchedule()
    {
        var id = NewSession(RealSix);

        var rotations = TryoutRepository.Rotations(_db, id);
        Assert.Equal(10, rotations.Count);
        Assert.All(rotations, r => Assert.Equal(1, r.Lobby));
        Assert.All(rotations, r => Assert.False(r.Played));
    }

    /// <summary>
    /// The exact arithmetic from the league's own sheet, reproduced. That session played only
    /// rotations 1 and 4 — Blue 8–1, then Blue 0–2 — and its totals were Rinny 8, Evil Twin 10,
    /// J3 10, Majin 3, Styk 1, Thor 1. Deriving the tally has to land on the same numbers.
    /// </summary>
    [Fact]
    public void Participants_DeriveTheSameWinTotalsTheLeaguesSheetShows()
    {
        var id = NewSession(RealSix);
        var seats = TryoutRepository.Participants(_db, id).ToDictionary(p => p.PlayerName, p => p.Seat);

        // Rotation 1 in the generated schedule is Blue [Rinny, Evil Twin, J3].
        var r1 = TryoutRepository.Rotations(_db, id).Single(r => r.RotationNumber == 1);
        Assert.Equal(
            [seats["Rinny"], seats["Evil Twin"], seats["J3"]],
            r1.Blue.Select(s => (long)s).OrderBy(s => s));

        TryoutRepository.SetResult(_db, id, 1, 1, blue: 8, orange: 1);
        TryoutRepository.SetResult(_db, id, 4, 1, blue: 0, orange: 2);

        var people = TryoutRepository.Participants(_db, id).ToDictionary(p => p.PlayerName, p => p.Wins);

        Assert.Equal(8, people["Rinny"]);
        Assert.Equal(10, people["Evil Twin"]);
        Assert.Equal(10, people["J3"]);
        Assert.Equal(3, people["Majin"]);
        Assert.Equal(1, people["Styk"]);
        Assert.Equal(1, people["Thor"]);
    }

    [Fact]
    public void Participants_CountLossesAndRotationsPlayedAsWell()
    {
        var id = NewSession(RealSix);
        TryoutRepository.SetResult(_db, id, 1, 1, blue: 8, orange: 1);

        var rinny = TryoutRepository.Participants(_db, id).Single(p => p.PlayerName == "Rinny");
        Assert.Equal(8, rinny.Wins);
        Assert.Equal(1, rinny.Losses);
        Assert.Equal(1, rinny.Played);
    }

    /// <summary>
    /// The rule that makes adding a late arrival safe: a played rotation describes lineups that
    /// actually took the field, so re-dealing must never touch it.
    /// </summary>
    [Fact]
    public void Regenerate_LeavesPlayedRotationsAloneAndOnlyReplacesTheTail()
    {
        var id = NewSession(RealSix);
        TryoutRepository.SetResult(_db, id, 1, 1, blue: 8, orange: 1);
        TryoutRepository.SetResult(_db, id, 2, 1, blue: 3, orange: 1);

        var before = TryoutRepository.Rotations(_db, id)
            .Where(r => r.RotationNumber <= 2)
            .Select(r => (r.RotationNumber, string.Join(",", r.Blue), r.BlueWins, r.OrangeWins))
            .ToList();

        TryoutRepository.AddParticipant(_db, id, "Wookie Caulk", null);
        TryoutRepository.Regenerate(_db, id);

        var after = TryoutRepository.Rotations(_db, id)
            .Where(r => r.RotationNumber <= 2)
            .Select(r => (r.RotationNumber, string.Join(",", r.Blue), r.BlueWins, r.OrangeWins))
            .ToList();

        Assert.Equal(before, after);

        // The new arrival only appears after the played rounds.
        var seat = TryoutRepository.Participants(_db, id).Single(p => p.PlayerName == "Wookie Caulk").Seat;
        var appears = TryoutRepository.Rotations(_db, id)
            .Where(r => r.Blue.Contains((int)seat) || r.Orange.Contains((int)seat))
            .Select(r => r.RotationNumber);
        Assert.All(appears, n => Assert.True(n > 2, $"a late arrival was dealt into played rotation {n}"));
    }

    [Fact]
    public void Regenerate_TwelvePlayers_OpensASecondLobby()
    {
        var id = NewSession([.. Enumerable.Range(1, 12).Select(i => $"P{i}")]);

        var rotations = TryoutRepository.Rotations(_db, id);
        Assert.Equal(2, rotations.Max(r => r.Lobby));
        foreach (var round in rotations.GroupBy(r => r.RotationNumber))
            Assert.Equal(12, round.SelectMany(r => r.Blue.Concat(r.Orange)).Distinct().Count());
    }

    [Fact]
    public void Regenerate_BelowSixPlayers_DealsNothingRatherThanAShortTeam()
    {
        var id = NewSession("A", "B", "C");
        Assert.Empty(TryoutRepository.Rotations(_db, id));
    }

    [Fact]
    public void Bench_RecordsWhoSatOutEachRound()
    {
        var id = NewSession([.. Enumerable.Range(1, 7).Select(i => $"P{i}")]);
        var bench = TryoutRepository.Bench(_db, id);

        Assert.NotEmpty(bench);
        Assert.All(bench.Values, b => Assert.Single(b));
    }

    [Fact]
    public void NotesAndVerdicts_Persist()
    {
        var id = NewSession(RealSix);
        var seat = TryoutRepository.Participants(_db, id).Single(p => p.PlayerName == "Rinny").Seat;

        TryoutRepository.SetNote(_db, id, seat, "1st Round Keeper / Could offer immediately after tryout");
        TryoutRepository.SetVerdict(_db, id, seat, "priority");

        var rinny = TryoutRepository.Participants(_db, id).Single(p => p.PlayerName == "Rinny");
        Assert.Equal("1st Round Keeper / Could offer immediately after tryout", rinny.Note);
        Assert.Equal("priority", rinny.Verdict);
    }

    [Fact]
    public void TargetRound_PersistsAndClears()
    {
        var id = NewSession(RealSix);
        var seat = TryoutRepository.Participants(_db, id).Single(p => p.PlayerName == "Rinny").Seat;

        TryoutRepository.SetTargetRound(_db, id, seat, 1);
        Assert.Equal(1, TryoutRepository.Participants(_db, id).Single(p => p.Seat == seat).TargetRound);

        TryoutRepository.SetTargetRound(_db, id, seat, null);
        Assert.Null(TryoutRepository.Participants(_db, id).Single(p => p.Seat == seat).TargetRound);
    }

    /// <summary>
    /// Undecided has to stay distinguishable from a real answer, so an out-of-range round is
    /// stored as null rather than clamped into a round the GM never picked.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(-1)]
    public void TargetRound_RefusesRoundsOutsideTheDraft(long round)
    {
        var id = NewSession(RealSix);
        var seat = TryoutRepository.Participants(_db, id).Single(p => p.PlayerName == "Rinny").Seat;

        TryoutRepository.SetTargetRound(_db, id, seat, 3);
        TryoutRepository.SetTargetRound(_db, id, seat, round);

        Assert.Null(TryoutRepository.Participants(_db, id).Single(p => p.Seat == seat).TargetRound);
    }

    [Fact]
    public void DeleteSession_RemovesItsRotationsAndParticipantsToo()
    {
        var id = NewSession(RealSix);
        TryoutRepository.DeleteSession(_db, id);

        Assert.Empty(TryoutRepository.Sessions(_db, "Tyrants of the Sea"));
        Assert.Empty(TryoutRepository.Rotations(_db, id));
        Assert.Empty(TryoutRepository.Participants(_db, id));
    }

    [Fact]
    public void RenameSession_ChangesOnlyThatSessionsName()
    {
        var id = NewSession(RealSix);
        var other = TryoutRepository.CreateSession(_db, "Tyrants of the Sea", "Other", null, "Rival", "2026-08-25");

        TryoutRepository.RenameSession(_db, id, "Week 2 rerun", "2026-08-26");

        var sessions = TryoutRepository.Sessions(_db, "Tyrants of the Sea");
        Assert.Equal("Week 2 rerun", sessions.Single(s => s.SessionId == id).Name);
        Assert.Equal("Other", sessions.Single(s => s.SessionId == other).Name);
        Assert.Equal(6, TryoutRepository.Participants(_db, id).Count);
    }
}
