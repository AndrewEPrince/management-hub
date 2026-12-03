using System.Text.Json;
using Dapper;
using GMHub.Core.Domain;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed class TryoutSession
{
    public long SessionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Tier { get; set; }
    public long? TierId { get; set; }
    public string CreatedAt { get; set; } = string.Empty;
}

public sealed class TryoutParticipant
{
    public long Seat { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public string? RscId { get; set; }
    public string? Note { get; set; }
    public string? Verdict { get; set; }

    /// <summary>Earliest round you'd spend on them. 1 is dearest, 6 cheapest; null = undecided.</summary>
    public long? TargetRound { get; set; }

    // Resolved from player_pool when the name matched, so a note sits next to what a pick costs.
    public double? Mmr { get; set; }
    public string? PoolTier { get; set; }
    public long? KeeperRound { get; set; }
    public string? ContractStatus { get; set; }

    /// <summary>Derived from the recorded series, never stored — see the repository remarks.</summary>
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Played { get; set; }
}

public sealed class TryoutRotationRow
{
    public long RotationNumber { get; set; }
    public long Lobby { get; set; }
    public IReadOnlyList<int> Blue { get; set; } = [];
    public IReadOnlyList<int> Orange { get; set; } = [];
    public int? BlueWins { get; set; }
    public int? OrangeWins { get; set; }
    public bool Played => BlueWins is not null || OrangeWins is not null;
}

/// <summary>
/// App-local: a tryout is the GM's own scouting log, so nothing here is ever written by a sync.
/// </summary>
/// <remarks>
/// Win totals are DERIVED from the recorded series on every read rather than stored. The
/// league's sheet keeps a running tally in its own column, which is exactly how a total ends up
/// disagreeing with the results below it once a score is corrected.
/// </remarks>
public static class TryoutRepository
{
    public static IReadOnlyList<TryoutSession> Sessions(SqliteConnection connection, string franchise)
        => connection.Query<TryoutSession>(
            """
            SELECT session_id AS SessionId, name AS Name, tier AS Tier,
                   tier_id AS TierId, created_at AS CreatedAt
            FROM tryout_sessions WHERE franchise_name = @franchise
            ORDER BY created_at DESC, session_id DESC;
            """, new { franchise }).ToList();

    public static long CreateSession(
        SqliteConnection connection, string franchise, string name, long? tierId, string? tier, string now)
        => connection.ExecuteScalar<long>(
            """
            INSERT INTO tryout_sessions (franchise_name, name, tier_id, tier, created_at, updated_at)
            VALUES (@franchise, @name, @tierId, @tier, @now, @now);
            SELECT last_insert_rowid();
            """, new { franchise, name, tierId, tier, now });

    public static void RenameSession(SqliteConnection connection, long sessionId, string name, string now)
        => connection.Execute(
            "UPDATE tryout_sessions SET name = @name, updated_at = @now WHERE session_id = @sessionId;",
            new { sessionId, name, now });

    public static void DeleteSession(SqliteConnection connection, long sessionId)
    {
        using var tx = connection.BeginTransaction();
        // SQLite only enforces ON DELETE CASCADE when foreign keys are switched on for the
        // connection, which is not guaranteed here, so the children go explicitly.
        connection.Execute("DELETE FROM tryout_rotations WHERE session_id = @sessionId;", new { sessionId }, tx);
        connection.Execute("DELETE FROM tryout_bench WHERE session_id = @sessionId;", new { sessionId }, tx);
        connection.Execute("DELETE FROM tryout_participants WHERE session_id = @sessionId;", new { sessionId }, tx);
        connection.Execute("DELETE FROM tryout_sessions WHERE session_id = @sessionId;", new { sessionId }, tx);
        tx.Commit();
    }

    // ---- participants ----

    public static IReadOnlyList<TryoutParticipant> Participants(SqliteConnection connection, long sessionId)
    {
        var people = connection.Query<TryoutParticipant>(
            """
            SELECT p.seat AS Seat, p.player_name AS PlayerName, p.rsc_id AS RscId,
                   p.note AS Note, p.verdict AS Verdict, p.target_round AS TargetRound,
                   pp.current_mmr AS Mmr, t.name AS PoolTier,
                   pp.keeper_round AS KeeperRound, pp.contract_status AS ContractStatus
            FROM tryout_participants p
            LEFT JOIN player_pool pp ON pp.rsc_id = p.rsc_id
            LEFT JOIN tiers t ON t.tier_id = pp.tier_id
            WHERE p.session_id = @sessionId
            ORDER BY p.seat;
            """, new { sessionId }).ToList();

        ApplyRecords(people, Rotations(connection, sessionId));
        return people;
    }

    /// <summary>
    /// Adds a participant at the next free seat. Seats are never reused, so a rotation that
    /// references a removed seat can be spotted rather than silently pointing at someone else.
    /// </summary>
    public static long AddParticipant(
        SqliteConnection connection, long sessionId, string playerName, string? rscId)
    {
        var seat = connection.ExecuteScalar<long>(
            "SELECT COALESCE(MAX(seat) + 1, 0) FROM tryout_participants WHERE session_id = @sessionId;",
            new { sessionId });

        connection.Execute(
            """
            INSERT INTO tryout_participants (session_id, seat, player_name, rsc_id)
            VALUES (@sessionId, @seat, @playerName, @rscId);
            """, new { sessionId, seat, playerName, rscId });

        return seat;
    }

    public static void RemoveParticipant(SqliteConnection connection, long sessionId, long seat)
        => connection.Execute(
            "DELETE FROM tryout_participants WHERE session_id = @sessionId AND seat = @seat;",
            new { sessionId, seat });

    public static void SetNote(SqliteConnection connection, long sessionId, long seat, string? note)
        => connection.Execute(
            "UPDATE tryout_participants SET note = @note WHERE session_id = @sessionId AND seat = @seat;",
            new { sessionId, seat, note });

    /// <param name="round">1–6, or null to clear it back to undecided.</param>
    public static void SetTargetRound(SqliteConnection connection, long sessionId, long seat, long? round)
        => connection.Execute(
            "UPDATE tryout_participants SET target_round = @round WHERE session_id = @sessionId AND seat = @seat;",
            new { sessionId, seat, round = round is >= 1 and <= 6 ? round : null });

    public static void SetVerdict(SqliteConnection connection, long sessionId, long seat, string? verdict)
        => connection.Execute(
            "UPDATE tryout_participants SET verdict = @verdict WHERE session_id = @sessionId AND seat = @seat;",
            new { sessionId, seat, verdict });

    // ---- rotations ----

    public static IReadOnlyList<TryoutRotationRow> Rotations(SqliteConnection connection, long sessionId)
        => connection.Query(
            """
            SELECT rotation_number AS RotationNumber, lobby AS Lobby,
                   blue_seats AS BlueSeats, orange_seats AS OrangeSeats,
                   blue_wins AS BlueWins, orange_wins AS OrangeWins
            FROM tryout_rotations WHERE session_id = @sessionId
            ORDER BY rotation_number, lobby;
            """, new { sessionId })
            .Select(r => new TryoutRotationRow
            {
                RotationNumber = (long)r.RotationNumber,
                Lobby = (long)r.Lobby,
                Blue = Seats((string)r.BlueSeats),
                Orange = Seats((string)r.OrangeSeats),
                BlueWins = r.BlueWins is null ? null : (int)(long)r.BlueWins,
                OrangeWins = r.OrangeWins is null ? null : (int)(long)r.OrangeWins,
            }).ToList();

    public static IReadOnlyDictionary<int, IReadOnlyList<int>> Bench(SqliteConnection connection, long sessionId)
        => connection.Query(
            "SELECT rotation_number AS RotationNumber, bench_seats AS BenchSeats FROM tryout_bench WHERE session_id = @sessionId;",
            new { sessionId })
            .ToDictionary(r => (int)(long)r.RotationNumber, r => Seats((string)r.BenchSeats));

    public static void SetResult(
        SqliteConnection connection, long sessionId, long rotation, long lobby, int? blue, int? orange)
        => connection.Execute(
            """
            UPDATE tryout_rotations SET blue_wins = @blue, orange_wins = @orange
            WHERE session_id = @sessionId AND rotation_number = @rotation AND lobby = @lobby;
            """, new { sessionId, rotation, lobby, blue, orange });

    /// <summary>
    /// Re-deals the schedule for the session's current roster.
    ///
    /// Rotations that already carry a result are LEFT ALONE, and only the unplayed tail is
    /// replaced. Adding a late arrival must not rewrite games that have already been played —
    /// their results would then describe lineups that never took the field.
    /// </summary>
    public static int Regenerate(SqliteConnection connection, long sessionId, int rounds = 10)
    {
        var seats = connection.Query<long>(
            "SELECT seat FROM tryout_participants WHERE session_id = @sessionId ORDER BY seat;",
            new { sessionId }).ToList();

        if (seats.Count < TryoutRotations.MinPlayers)
        {
            // Not enough to field two teams. Clear the unplayed tail so the schedule never shows
            // a lineup that the current roster cannot actually field.
            connection.Execute(
                "DELETE FROM tryout_rotations WHERE session_id = @sessionId AND blue_wins IS NULL AND orange_wins IS NULL;",
                new { sessionId });
            return 0;
        }

        var playedRounds = connection.Query<long>(
            """
            SELECT DISTINCT rotation_number FROM tryout_rotations
            WHERE session_id = @sessionId AND (blue_wins IS NOT NULL OR orange_wins IS NOT NULL)
            ORDER BY rotation_number;
            """, new { sessionId }).ToHashSet();

        var keepThrough = playedRounds.Count == 0 ? 0 : playedRounds.Max();
        var plan = TryoutRotations.Generate(seats.Count, rounds);

        using var tx = connection.BeginTransaction();

        connection.Execute(
            """
            DELETE FROM tryout_rotations
            WHERE session_id = @sessionId AND rotation_number > @keepThrough;
            """, new { sessionId, keepThrough }, tx);
        connection.Execute(
            "DELETE FROM tryout_bench WHERE session_id = @sessionId AND rotation_number > @keepThrough;",
            new { sessionId, keepThrough }, tx);

        // Seat numbers are not contiguous once someone has been removed, so the generator's
        // 0..n-1 indices are mapped back onto the real seats in order.
        string Map(IReadOnlyList<int> idx) =>
            JsonSerializer.Serialize(idx.Select(i => seats[i]).OrderBy(s => s).ToArray());

        foreach (var r in plan.Rotations.Where(r => r.Number > keepThrough))
        {
            connection.Execute(
                """
                INSERT OR REPLACE INTO tryout_rotations
                    (session_id, rotation_number, lobby, blue_seats, orange_seats)
                VALUES (@sessionId, @number, @lobby, @blue, @orange);
                """,
                new { sessionId, number = r.Number, lobby = r.Lobby, blue = Map(r.Blue), orange = Map(r.Orange) },
                tx);
        }

        foreach (var (round, benched) in plan.Bench.Where(b => b.Key > keepThrough))
        {
            connection.Execute(
                """
                INSERT OR REPLACE INTO tryout_bench (session_id, rotation_number, bench_seats)
                VALUES (@sessionId, @round, @bench);
                """,
                new { sessionId, round, bench = Map(benched) }, tx);
        }

        tx.Commit();
        return plan.Rounds;
    }

    /// <summary>One tryout appearance, for the scouting card in the Roster Planner.</summary>
    public sealed class ScoutingEntry
    {
        public long SessionId { get; set; }
        public string SessionName { get; set; } = string.Empty;
        public string? Tier { get; set; }
        public string CreatedAt { get; set; } = string.Empty;
        public long Seat { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public string? Note { get; set; }
        public string? Verdict { get; set; }
        public long? TargetRound { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public int Played { get; set; }
    }

    /// <summary>
    /// Every tryout this player has appeared in for this franchise, newest first.
    ///
    /// Matched on rsc_id, so a participant who was never linked to the pool will not surface
    /// here. That is the honest behaviour: linking on name alone would attach one player's
    /// scouting notes to another who happens to share a handle.
    /// </summary>
    public static IReadOnlyList<ScoutingEntry> ScoutingFor(
        SqliteConnection connection, string franchise, string rscId)
    {
        var entries = connection.Query<ScoutingEntry>(
            """
            SELECT s.session_id AS SessionId, s.name AS SessionName, s.tier AS Tier,
                   s.created_at AS CreatedAt, p.seat AS Seat, p.player_name AS PlayerName,
                   p.note AS Note, p.verdict AS Verdict, p.target_round AS TargetRound
            FROM tryout_participants p
            JOIN tryout_sessions s ON s.session_id = p.session_id
            WHERE s.franchise_name = @franchise AND p.rsc_id = @rscId
            ORDER BY s.created_at DESC, s.session_id DESC;
            """, new { franchise, rscId }).ToList();

        // Records are derived per session, the same arithmetic the tryout view uses.
        foreach (var e in entries)
        {
            foreach (var r in Rotations(connection, e.SessionId))
            {
                if (!r.Played) continue;
                var blue = r.BlueWins ?? 0;
                var orange = r.OrangeWins ?? 0;
                if (r.Blue.Contains((int)e.Seat)) { e.Wins += blue; e.Losses += orange; e.Played++; }
                else if (r.Orange.Contains((int)e.Seat)) { e.Wins += orange; e.Losses += blue; e.Played++; }
            }
        }

        return entries;
    }

    // ---- helpers ----

    private static IReadOnlyList<int> Seats(string json)
    {
        try { return JsonSerializer.Deserialize<int[]>(json) ?? []; }
        catch { return []; }
    }

    /// <summary>
    /// A player's wins are their side's series wins summed across every rotation they played —
    /// the same arithmetic the league's sheet does, recomputed rather than stored.
    /// </summary>
    private static void ApplyRecords(
        IReadOnlyList<TryoutParticipant> people, IReadOnlyList<TryoutRotationRow> rotations)
    {
        var bySeat = people.ToDictionary(p => (int)p.Seat);

        foreach (var r in rotations)
        {
            if (!r.Played) continue;
            var blue = r.BlueWins ?? 0;
            var orange = r.OrangeWins ?? 0;

            foreach (var seat in r.Blue)
                if (bySeat.TryGetValue(seat, out var p)) { p.Wins += blue; p.Losses += orange; p.Played++; }

            foreach (var seat in r.Orange)
                if (bySeat.TryGetValue(seat, out var p)) { p.Wins += orange; p.Losses += blue; p.Played++; }
        }
    }
}
