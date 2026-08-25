using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

/// <summary>Settable properties rather than a positional record — SQLite widens INTEGER to
/// Int64, which constructor matching won't accept.</summary>
public sealed class BoardEntry
{
    public long EntryId { get; set; }
    public long TierId { get; set; }
    public string Tier { get; set; } = string.Empty;
    public long TierRank { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string? Note { get; set; }
    public long Rank { get; set; }
    /// <summary>Set when the entry came from picking a real pick, null when it was typed.</summary>
    public long? Round { get; set; }
    public long? OverallNumber { get; set; }
}

public static class TradeBoardRepository
{
    /// <summary>The lanes, in the order the sheet lists them.</summary>
    public static readonly string[] Categories =
        ["trade_up", "trade_down", "trade_for", "trade_away", "players"];

    /// <summary>
    /// One franchise's whole board, in the order the lanes are displayed rather than
    /// alphabetically — "trade_down" sorting before "trade_away" is an accident of spelling,
    /// not something a caller should have to know about. Tier comes along for the card's tag.
    /// </summary>
    public static IReadOnlyList<BoardEntry> List(SqliteConnection connection, string franchiseName)
    {
        // Built from Categories so the ordering can't drift from the lane list itself.
        var laneOrder = string.Join(" ",
            Categories.Select((c, i) => $"WHEN '{c}' THEN {i}"));

        return connection.Query<BoardEntry>(
            $"""
            SELECT e.entry_id AS EntryId, e.tier_id AS TierId, t.name AS Tier,
                   t.rank_order AS TierRank, e.category AS Category, e.text AS Text,
                   e.note AS Note, e.rank AS Rank,
                   e.round AS Round, e.overall_number AS OverallNumber
            FROM trade_board_entries e
            JOIN tiers t ON t.tier_id = e.tier_id
            WHERE e.franchise_name = @franchiseName
            ORDER BY CASE e.category {laneOrder} ELSE 99 END, e.rank;
            """,
            new { franchiseName }).ToList();
    }

    /// <param name="round">Set when the entry was picked from real inventory rather than typed.</param>
    public static long Add(
        SqliteConnection connection, string franchiseName, int tierId, string category, string text,
        int? round = null, int? overallNumber = null)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0) throw new ArgumentException("An entry needs some text.", nameof(text));
        RequireKnownCategory(category);

        var now = DateTime.UtcNow.ToString("O");
        // Appended to the end of its own lane, so adding never reshuffles what's there.
        return connection.QuerySingle<long>(
            """
            INSERT INTO trade_board_entries
                (franchise_name, tier_id, category, text, note, rank,
                 round, overall_number, created_at, updated_at)
            VALUES (@franchiseName, @tierId, @category, @trimmed, NULL,
                    COALESCE((SELECT MAX(rank) FROM trade_board_entries
                              WHERE franchise_name = @franchiseName AND category = @category), 0) + 1,
                    @round, @overallNumber, @now, @now)
            RETURNING entry_id;
            """,
            new { franchiseName, tierId, category, trimmed, round, overallNumber, now });
    }

    /// <summary>
    /// Whether this exact pick is already on the board in this lane, so the picker can grey
    /// it out instead of letting the same 4th-rounder be listed twice.
    /// </summary>
    public static bool AlreadyOnBoard(
        SqliteConnection connection, string franchiseName, string category, int tierId, int round, int? overallNumber)
        => connection.ExecuteScalar<long>(
            """
            SELECT COUNT(*) FROM trade_board_entries
            WHERE franchise_name = @franchiseName AND category = @category
              AND tier_id = @tierId AND round = @round
              AND COALESCE(overall_number, -1) = COALESCE(@overallNumber, -1);
            """,
            new { franchiseName, category, tierId, round, overallNumber }) > 0;

    /// <summary>Whole-entry save from the overlay. Null leaves a field alone.</summary>
    public static void Update(
        SqliteConnection connection, long entryId,
        string? text = null, string? note = null, int? tierId = null, string? category = null)
    {
        if (category is not null) RequireKnownCategory(category);

        var trimmedText = text?.Trim();
        if (text is not null && trimmedText!.Length == 0)
            throw new ArgumentException("An entry needs some text.", nameof(text));

        connection.Execute(
            """
            UPDATE trade_board_entries SET
                text     = COALESCE(@trimmedText, text),
                -- An empty note means "cleared", so it can't use COALESCE.
                note     = CASE WHEN @setNote = 1 THEN @note ELSE note END,
                tier_id  = COALESCE(@tierId, tier_id),
                category = COALESCE(@category, category),
                updated_at = @now
            WHERE entry_id = @entryId;
            """,
            new
            {
                entryId, trimmedText, category, tierId,
                setNote = note is null ? 0 : 1,
                note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                now = DateTime.UtcNow.ToString("O")
            });
    }

    public static void Remove(SqliteConnection connection, long entryId)
        => connection.Execute("DELETE FROM trade_board_entries WHERE entry_id = @entryId;", new { entryId });

    /// <summary>
    /// Fails loudly on an unknown lane. The table has a CHECK for this, but a constraint
    /// violation surfaces as an opaque SQLite error rather than something readable.
    /// </summary>
    private static void RequireKnownCategory(string category)
    {
        if (!Categories.Contains(category))
            throw new ArgumentException(
                $"'{category}' isn't a board lane. Expected one of: {string.Join(", ", Categories)}.",
                nameof(category));
    }
}
