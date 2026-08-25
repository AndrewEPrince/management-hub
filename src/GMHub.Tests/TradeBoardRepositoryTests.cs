using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

public class TradeBoardRepositoryTests : IDisposable
{
    private const string Mine = "Tyrants of the Sea";
    private const string Theirs = "D20";
    private const int Master = 2;
    private const int Elite = 3;

    private readonly string _dbPath;
    private readonly SqliteConnection _db;

    public TradeBoardRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gmhub_bd_{Guid.NewGuid():N}.db");
        DbInitializer.Initialize($"Data Source={_dbPath}");
        _db = new SqliteConnection($"Data Source={_dbPath}");
        _db.Open();
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public void EntriesComeBackGroupedByLane_InTheOrderTheyWereAdded()
    {
        TradeBoardRepository.Add(_db, Mine, Elite, "trade_away", "3rd Round (46)");
        TradeBoardRepository.Add(_db, Mine, Elite, "trade_away", "4th Round (75)");
        TradeBoardRepository.Add(_db, Mine, Master, "trade_down", "1st Round (16)");

        var entries = TradeBoardRepository.List(_db, Mine);

        Assert.Equal(3, entries.Count);
        // Adding appends, so a new entry never reshuffles what's already there.
        Assert.Equal(["1st Round (16)", "3rd Round (46)", "4th Round (75)"],
            entries.Select(e => e.Text));
        Assert.Equal("Master", entries[0].Tier);
    }

    [Fact]
    public void OneFranchisesBoardIsInvisibleToAnother()
    {
        // The board is a private scratchpad. Leaking it would hand a rival your whole plan.
        TradeBoardRepository.Add(_db, Mine, Elite, "trade_for", "2nd round");

        Assert.Single(TradeBoardRepository.List(_db, Mine));
        Assert.Empty(TradeBoardRepository.List(_db, Theirs));
    }

    [Fact]
    public void ANoteCanBeAddedAndThenCleared()
    {
        var id = TradeBoardRepository.Add(_db, Mine, Master, "players", "Jolt (1st – 1645)");

        TradeBoardRepository.Update(_db, id, note: "Player NOT aware");
        Assert.Equal("Player NOT aware", TradeBoardRepository.List(_db, Mine).Single().Note);

        // An empty note means "cleared", which a COALESCE-based update would silently ignore.
        TradeBoardRepository.Update(_db, id, note: "");
        Assert.Null(TradeBoardRepository.List(_db, Mine).Single().Note);
    }

    [Fact]
    public void UpdatingOneFieldLeavesTheOthersAlone()
    {
        var id = TradeBoardRepository.Add(_db, Mine, Master, "trade_away", "4th Round");
        TradeBoardRepository.Update(_db, id, note: "help with a 2nd");

        TradeBoardRepository.Update(_db, id, text: "4th Round (help with a 2nd)");

        var entry = TradeBoardRepository.List(_db, Mine).Single();
        Assert.Equal("4th Round (help with a 2nd)", entry.Text);
        Assert.Equal("help with a 2nd", entry.Note);   // not wiped by the text edit
        Assert.Equal("trade_away", entry.Category);
        Assert.Equal(Master, (int)entry.TierId);
    }

    [Fact]
    public void AnEntryCanMoveLaneAndTier_WhichIsHowPlansChange()
    {
        var id = TradeBoardRepository.Add(_db, Mine, Elite, "trade_for", "2nd Round");

        TradeBoardRepository.Update(_db, id, category: "trade_away", tierId: Master);

        var entry = TradeBoardRepository.List(_db, Mine).Single();
        Assert.Equal("trade_away", entry.Category);
        Assert.Equal("Master", entry.Tier);
    }

    [Fact]
    public void Remove_TakesOnlyThatEntry()
    {
        var keep = TradeBoardRepository.Add(_db, Mine, Elite, "trade_away", "3rd Round");
        var drop = TradeBoardRepository.Add(_db, Mine, Elite, "trade_away", "4th Round");

        TradeBoardRepository.Remove(_db, drop);

        var left = TradeBoardRepository.List(_db, Mine).Single();
        Assert.Equal(keep, left.EntryId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEntryWithNoTextIsRefused(string text)
    {
        // A blank card is unreadable on the board and impossible to identify in the overlay.
        Assert.Throws<ArgumentException>(() =>
            TradeBoardRepository.Add(_db, Mine, Elite, "trade_away", text));
    }

    [Fact]
    public void AnUnknownLaneIsRefusedWithSomethingReadable()
    {
        // The table has a CHECK for this, but a constraint violation surfaces as an opaque
        // SQLite error rather than a message naming the valid lanes.
        var ex = Assert.Throws<ArgumentException>(() =>
            TradeBoardRepository.Add(_db, Mine, Elite, "trade_sideways", "whatever"));
        Assert.Contains("trade_up", ex.Message);
    }

    [Fact]
    public void TextIsTrimmed_SoStrayWhitespaceDoesntShiftTheLayout()
    {
        TradeBoardRepository.Add(_db, Mine, Elite, "trade_away", "  4th Round (75)  ");
        Assert.Equal("4th Round (75)", TradeBoardRepository.List(_db, Mine).Single().Text);
    }

    [Fact]
    public void EveryLaneTheUiOffersIsAcceptedByTheDatabase()
    {
        // Keeps the CHECK constraint and the exported lane list from drifting apart.
        foreach (var category in TradeBoardRepository.Categories)
            TradeBoardRepository.Add(_db, Mine, Elite, category, $"something for {category}");

        Assert.Equal(TradeBoardRepository.Categories.Length,
            _db.ExecuteScalar<int>("SELECT COUNT(*) FROM trade_board_entries;"));
    }
}
