using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

/// <summary>What one scout entered for one player. Settable properties, not a positional
/// record: SQLite hands integers back as Int64 and Dapper cannot bind those to a constructor.</summary>
public sealed class ScoutSheet
{
    public long EntryId { get; set; }
    public string Scout { get; set; } = "";
    /// <summary>The name to show for <see cref="Scout"/>, which may itself be an id.</summary>
    public string ScoutName { get; set; } = "";
    public long? Possession { get; set; }
    public long? DefRotations { get; set; }
    public long? OffRotations { get; set; }
    public long? Personality { get; set; }
    public long? DecisionMaking { get; set; }
    public string? Note { get; set; }

    /// <summary>The five ratings in the order every screen shows them.</summary>
    public long?[] Ratings => [Possession, DefRotations, OffRotations, Personality, DecisionMaking];
}

public sealed class LonglistEntry
{
    public long EntryId { get; set; }
    public string? RscId { get; set; }
    public string PlayerName { get; set; } = "";
    public string? Designation { get; set; }
    public long Priority { get; set; }
    public long? TargetRound { get; set; }
    public double? Mmr { get; set; }
    public long? TierId { get; set; }
    public string? Tier { get; set; }
    public long? TierRank { get; set; }
    public long? KeeperRound { get; set; }
    public string? ContractStatus { get; set; }
    public long OnShortlist { get; set; }

    /// <summary>Every scout's sheet for this player, filled in after the query.</summary>
    public List<ScoutSheet> Sheets { get; set; } = [];

    /// <summary>
    /// One score per category: the mean of every scout who rated it. A scout who left a
    /// category blank is simply not counted there, rather than dragging it down as a zero.
    /// </summary>
    public double?[] Scores => ScoresUsing((_, _, rating) => rating);

    /// <summary>The mean of the category scores, so a category three scouts rated does not
    /// outweigh one that a single scout rated. Null until somebody has rated something.</summary>
    public double? Overall => Mean(Scores);

    /// <summary>How each scout's ratings are weighed, set when the list is read. Null means
    /// nothing is adjusted and the adjusted scores equal the typed ones.</summary>
    public ScoutTendencies? Tendencies { get; set; }

    /// <summary>The same scores with each rating first restated for its scout's habits — see
    /// <see cref="ScoutTendencies"/>. Averaging happens AFTER adjusting, so each scout's
    /// number is corrected for that scout before the scouts are combined.</summary>
    public double?[] AdjustedScores => Tendencies is null
        ? Scores
        : ScoresUsing((scout, category, rating) => Tendencies.Adjust(scout, category, rating));

    public double? AdjustedOverall => Mean(AdjustedScores);

    private double?[] ScoresUsing(Func<string, int, double, double> worth)
        => Enumerable.Range(0, LonglistRepository.Categories.Length)
            .Select(i =>
            {
                var given = Sheets.Where(s => s.Ratings[i] is not null)
                    .Select(s => worth(s.Scout, i, s.Ratings[i]!.Value)).ToList();
                return given.Count == 0 ? (double?)null : given.Average();
            })
            .ToArray();

    private static double? Mean(double?[] scores)
    {
        var have = scores.Where(v => v is not null).Select(v => v!.Value).ToList();
        return have.Count == 0 ? null : have.Average();
    }

    /// <summary>How many scouts have rated at least one category. A note alone is not scouting.</summary>
    public int ScoutCount => Sheets.Count(s => s.Ratings.Any(r => r is not null));
}

/// <summary>
/// The longlist and the scouting behind it. See migration 0023 for why ratings are stored raw.
/// </summary>
public static class LonglistRepository
{
    /// <summary>Category keys, in display order, mapped to their columns. The key is what the
    /// UI sends; it is looked up here rather than spliced into SQL.</summary>
    public static readonly (string Key, string Column)[] Categories =
    [
        ("possession", "possession"),
        ("defRotations", "def_rotations"),
        ("offRotations", "off_rotations"),
        ("personality", "personality"),
        ("decisionMaking", "decision_making"),
    ];

    public const string DoNotDraft = "dnd";

    /// <summary>What you will do about a player. Priority is not one of these — it is a
    /// separate mark that can sit beside Draft or Sign (see migration 0024).</summary>
    public static readonly string[] Designations = ["draft", "sign", DoNotDraft];

    public const int MinRating = 1;
    public const int MaxRating = 10;

    public static IReadOnlyList<LonglistEntry> List(SqliteConnection connection, string franchiseName)
    {
        var entries = connection.Query<LonglistEntry>(
            """
            SELECT le.entry_id AS EntryId, le.rsc_id AS RscId, le.player_name AS PlayerName,
                   le.designation AS Designation, le.priority AS Priority,
                   le.target_round AS TargetRound,
                   pp.current_mmr AS Mmr, pp.tier_id AS TierId, t.name AS Tier,
                   t.rank_order AS TierRank, pp.keeper_round AS KeeperRound,
                   pp.contract_status AS ContractStatus,
                   EXISTS (
                       SELECT 1 FROM shortlist_entries se
                       WHERE se.franchise_name = le.franchise_name
                         AND COALESCE(se.rsc_id, se.player_name) = COALESCE(le.rsc_id, le.player_name)
                   ) AS OnShortlist
            FROM longlist_entries le
            LEFT JOIN player_pool pp ON pp.rsc_id = le.rsc_id
            LEFT JOIN tiers t ON t.tier_id = pp.tier_id
            WHERE le.franchise_name = @franchiseName
            ORDER BY le.entry_id;
            """, new { franchiseName }).ToList();

        var sheets = connection.Query<ScoutSheet>(
            """
            SELECT sr.entry_id AS EntryId, sr.scout AS Scout,
                   COALESCE(sc.display_name, sr.scout) AS ScoutName, sr.possession AS Possession,
                   sr.def_rotations AS DefRotations, sr.off_rotations AS OffRotations,
                   sr.personality AS Personality, sr.decision_making AS DecisionMaking,
                   sr.note AS Note
            FROM scout_ratings sr
            JOIN longlist_entries le ON le.entry_id = sr.entry_id
            LEFT JOIN scouts sc ON sc.scout = sr.scout
            WHERE le.franchise_name = @franchiseName
            ORDER BY ScoutName;
            """, new { franchiseName }).ToList();

        // A scout's habit is measured across EVERY player they have rated, which is why it is
        // worked out here from the whole list rather than one card at a time.
        var tendencies = new ScoutTendencies(sheets, Categories.Length);
        var byEntry = sheets.ToLookup(s => s.EntryId);
        foreach (var e in entries)
        {
            e.Sheets = byEntry[e.EntryId].ToList();
            e.Tendencies = tendencies;
        }
        return entries;
    }

    /// <returns>False when the player is already on the longlist.</returns>
    public static bool Add(SqliteConnection connection, string franchiseName, string? rscId, string playerName)
    {
        var added = connection.Execute(
            """
            INSERT INTO longlist_entries (franchise_name, rsc_id, player_name, created_at)
            SELECT @franchiseName, @rscId, @playerName, @createdAt
            WHERE NOT EXISTS (
                SELECT 1 FROM longlist_entries
                WHERE franchise_name = @franchiseName
                  AND COALESCE(rsc_id, player_name) = COALESCE(@rscId, @playerName));
            """,
            new { franchiseName, rscId, playerName, createdAt = DateTime.UtcNow.ToString("O") });
        return added > 0;
    }

    public static void Remove(SqliteConnection connection, long entryId)
    {
        using var tx = connection.BeginTransaction();
        // Deleted by hand: foreign keys are not switched on for these connections, so the
        // ON DELETE CASCADE in the schema would not fire and the ratings would be orphaned.
        connection.Execute("DELETE FROM scout_ratings WHERE entry_id = @entryId;", new { entryId }, tx);
        connection.Execute("DELETE FROM longlist_entries WHERE entry_id = @entryId;", new { entryId }, tx);
        tx.Commit();
    }

    /// <summary>
    /// Sets what you will do about a player: draft, sign, do not draft, or (null) undecided.
    /// A player has one of these at a time. Choosing DND also drops their priority mark,
    /// because a player you will not take cannot be one to focus on.
    /// </summary>
    public static void SetDesignation(SqliteConnection connection, long entryId, string? designation)
    {
        if (designation is not null && !Designations.Contains(designation))
            throw new ArgumentException($"Unknown designation '{designation}'.", nameof(designation));
        connection.Execute(
            """
            UPDATE longlist_entries
            SET designation = @designation,
                priority = CASE WHEN @designation = @dnd THEN 0 ELSE priority END
            WHERE entry_id = @entryId;
            """,
            new { entryId, designation, dnd = DoNotDraft });
    }

    /// <summary>
    /// Marks, or unmarks, a player as one to focus on. It sits alongside Draft or Sign.
    /// Marking a DND player a priority lifts the DND, for the same reason as above: the two
    /// cannot both be true, and the newer decision is the one that stands.
    /// </summary>
    public static void SetPriority(SqliteConnection connection, long entryId, bool priority)
        => connection.Execute(
            """
            UPDATE longlist_entries
            SET priority = @flag,
                designation = CASE WHEN @flag = 1 AND designation = @dnd THEN NULL ELSE designation END
            WHERE entry_id = @entryId;
            """,
            new { entryId, flag = priority ? 1 : 0, dnd = DoNotDraft });

    public static void SetTargetRound(SqliteConnection connection, long entryId, long? round)
    {
        if (round is < 1 or > 6)
            throw new ArgumentOutOfRangeException(nameof(round), round, "A round is 1 to 6.");
        connection.Execute(
            "UPDATE longlist_entries SET target_round = @round WHERE entry_id = @entryId;",
            new { entryId, round });
    }

    /// <summary>Sets, or with a null clears, one scout's rating in one category.</summary>
    public static void SetRating(
        SqliteConnection connection, long entryId, string scout, string category, long? value)
    {
        var column = Categories.FirstOrDefault(c => c.Key == category).Column
            ?? throw new ArgumentException($"Unknown category '{category}'.", nameof(category));
        if (value is < MinRating or > MaxRating)
            throw new ArgumentOutOfRangeException(nameof(value), value, $"A rating is {MinRating} to {MaxRating}.");

        // `column` comes from the fixed list above, never from the caller, so it is safe to
        // place in the statement; the values themselves are still parameters.
        connection.Execute(
            $"""
            INSERT INTO scout_ratings (entry_id, scout, {column}, updated_at)
            VALUES (@entryId, @scout, @value, @now)
            ON CONFLICT(entry_id, scout) DO UPDATE SET {column} = excluded.{column}, updated_at = excluded.updated_at;
            """,
            new { entryId, scout, value, now = DateTime.UtcNow.ToString("O") });
    }

    /// <summary>The key ratings are filed under before anyone has logged in.</summary>
    public const string LocalScout = "You";

    /// <summary>Records, or updates, the name to show for a scout key.</summary>
    public static void NameScout(SqliteConnection connection, string scout, string displayName)
        => connection.Execute(
            """
            INSERT INTO scouts (scout, display_name) VALUES (@scout, @displayName)
            ON CONFLICT(scout) DO UPDATE SET display_name = excluded.display_name;
            """, new { scout, displayName });

    /// <summary>
    /// Hands the ratings made before logging in to the scout who just logged in, so scouting
    /// done first and identified second is not left stranded under "You".
    ///
    /// Where that scout has already rated the same player, their existing sheet wins and the
    /// anonymous one is left where it is: two sheets cannot be merged without choosing between
    /// numbers, and that is not a choice to make silently.
    /// </summary>
    /// <returns>How many sheets changed hands.</returns>
    public static int ClaimLocalRatings(SqliteConnection connection, string scout)
        => connection.Execute(
            """
            UPDATE scout_ratings SET scout = @scout
            WHERE scout = @local
              AND entry_id NOT IN (SELECT entry_id FROM scout_ratings WHERE scout = @scout);
            """, new { scout, local = LocalScout });

    public static void SetNote(SqliteConnection connection, long entryId, string scout, string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        connection.Execute(
            """
            INSERT INTO scout_ratings (entry_id, scout, note, updated_at)
            VALUES (@entryId, @scout, @note, @now)
            ON CONFLICT(entry_id, scout) DO UPDATE SET note = excluded.note, updated_at = excluded.updated_at;
            """,
            new { entryId, scout, note, now = DateTime.UtcNow.ToString("O") });
    }
}
