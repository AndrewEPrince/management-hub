using GMHub.Core.Domain;
using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// The franchise's own Draft Planner, read DURING a draft rather than after one. Mid-draft the
/// board is mostly empty: every pick slot for the whole season exists as a row from the start,
/// and the player columns fill in one at a time as selections are made.
/// </summary>
public class DraftBoardMapperTests
{
    private static readonly string[] Header =
        ["Tier", "Round #", "Pick #", "Pick / Round", "Pick Owner", "Team", "RSC ID",
         "Player Name", "Discord ID", "Bot Command", "Announced?"];

    private static string[] Row(
        string tier, string round, string pick, string team, string rscId, string name,
        string discord = "123456789012345678")
        => [tier, round, pick, "1", "someGm", team, rscId, name, discord, "", ""];

    /// <summary>A slot that exists but has not been used yet — most of the board, mid-draft.</summary>
    private static string[] Empty(string tier, string round, string pick)
        => [tier, round, pick, "1", "", "", "", "", "", "", ""];

    [Fact]
    public void Parse_ReadsARealRow()
    {
        var (rows, warnings) = DraftBoardMapper.Parse([
            Header, Row("Premier", "1", "1", "Krakens", "RSC008362", "flash.", "463097635759194112")]);

        Assert.Empty(warnings);
        var r = Assert.Single(rows);
        Assert.Equal("RSC008362", r.RscId);
        Assert.Equal("flash.", r.PlayerName);
        Assert.Equal(Tier.Premier, r.Tier);
        Assert.Equal(1, r.Round);
        Assert.Equal(1, r.Pick);
        Assert.Equal("Krakens", r.Team);
        Assert.Equal("463097635759194112", r.DiscordId);
    }

    /// <summary>
    /// The mid-draft case. Unfilled slots must produce nothing at all — a row with a pick
    /// number and no player is a selection that has not happened, and turning it into an entry
    /// would invent a drafted player with a blank name.
    /// </summary>
    [Fact]
    public void Parse_IgnoresPickSlotsNobodyHasUsedYet()
    {
        var (rows, _) = DraftBoardMapper.Parse([
            Header,
            Row("Premier", "1", "1", "Krakens", "RSC1", "flash."),
            Empty("Premier", "1", "2"),
            Empty("Premier", "1", "3"),
            Row("Premier", "2", "38", "Krakens", "RSC2", "Stormy Wormy."),
            Empty("Premier", "3", "60"),
        ]);

        Assert.Equal(["flash.", "Stormy Wormy."], rows.Select(r => r.PlayerName));
    }

    /// <summary>A slot with a team pencilled in but no player is still not a pick.</summary>
    [Fact]
    public void Parse_IgnoresASlotThatNamesATeamButNoPlayer()
    {
        var (rows, _) = DraftBoardMapper.Parse([
            Header, ["Premier", "1", "2", "1", "dyl", "Krakens", "", "", "", "", ""]]);

        Assert.Empty(rows);
    }

    /// <summary>
    /// Growth between two polls: the board gains a pick and the reader simply sees one more.
    /// Nothing is remembered between reads, which is what makes repeated polling safe.
    /// </summary>
    [Fact]
    public void Parse_OfAGrowingBoard_ReturnsOnlyWhatHasBeenPicked()
    {
        var before = DraftBoardMapper.Parse([
            Header, Row("Premier", "1", "1", "Krakens", "RSC1", "flash."), Empty("Premier", "1", "2")]).Players;

        var after = DraftBoardMapper.Parse([
            Header,
            Row("Premier", "1", "1", "Krakens", "RSC1", "flash."),
            Row("Premier", "1", "2", "Long Beards", "RSC2", "someone else"),
        ]).Players;

        Assert.Single(before);
        Assert.Equal(2, after.Count);
        Assert.Equal("flash.", after[0].PlayerName);
    }

    [Fact]
    public void Parse_KeepsTheFirstEntryWhenAPlayerAppearsTwice()
    {
        var (rows, _) = DraftBoardMapper.Parse([
            Header,
            Row("Premier", "1", "1", "Krakens", "RSC1", "flash."),
            Row("Premier", "4", "80", "Long Beards", "RSC1", "flash."),
        ]);

        var r = Assert.Single(rows);
        Assert.Equal(1, r.Pick);
        Assert.Equal("Krakens", r.Team);
    }

    /// <summary>
    /// A second tier table sits to the right of this tab. Finding columns by name means the
    /// first "Tier" wins; reading by position would drift into the wrong block.
    /// </summary>
    [Fact]
    public void Parse_IsNotConfusedByTheSecondTierTableToTheRight()
    {
        string[] wide = [.. Header, "Tier", "# Teams", "Team", "Franchise", "GM Name"];
        string[] row =
            [.. Row("Premier", "1", "1", "Krakens", "RSC1", "flash."),
             "Legend", "8", "Pixel Picassos", "Art Club", "Irishhhh"];

        var r = Assert.Single(DraftBoardMapper.Parse([wide, row]).Players);
        Assert.Equal(Tier.Premier, r.Tier);
        Assert.Equal("Krakens", r.Team);
    }

    [Fact]
    public void Parse_KeepsATierTheAppDoesNotKnowRatherThanDroppingThePick()
    {
        var (rows, _) = DraftBoardMapper.Parse([
            Header, Row("Platinum", "1", "1", "Krakens", "RSC1", "flash.")]);

        var r = Assert.Single(rows);
        Assert.Null(r.Tier);
        Assert.Equal("Platinum", r.TierText);
    }

    [Fact]
    public void Parse_WarnsRatherThanGuessingWhenTheColumnsAreMissing()
    {
        var (rows, warnings) = DraftBoardMapper.Parse(
            [["Tier", "Round #", "Team"], ["Premier", "1", "Krakens"]]);

        Assert.Empty(rows);
        Assert.Contains(warnings, w => w.Contains("Draft Board Data"));
    }

    [Fact]
    public void Parse_OfAnEmptyBoardYieldsNothing()
    {
        Assert.Empty(DraftBoardMapper.Parse([Header]).Players);
        Assert.Empty(DraftBoardMapper.Parse([]).Players);
    }
}
