using GMHub.Core.Domain;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Asserted against the two hand-written examples supplied as ground truth, because the
/// league spreadsheet's own generator produces the wrong format.
/// </summary>
public class TradeTextTests
{
    [Fact]
    public void Ordinal_HandlesTheEnglishExceptions()
    {
        Assert.Equal("1st", TradeText.Ordinal(1));
        Assert.Equal("2nd", TradeText.Ordinal(2));
        Assert.Equal("3rd", TradeText.Ordinal(3));
        Assert.Equal("4th", TradeText.Ordinal(4));
        Assert.Equal("11th", TradeText.Ordinal(11));
        Assert.Equal("12th", TradeText.Ordinal(12));
        Assert.Equal("13th", TradeText.Ordinal(13));
        Assert.Equal("21st", TradeText.Ordinal(21));
    }

    [Fact]
    public void ReproducesTheWorkedExample_DylSide()
    {
        // Deliberately supplied out of order to prove the sort, not the input order.
        var side = new TradeSide(
            ReceivingGm: "dyl",
            Picks:
            [
                new(Tier.Prospect, 6, 108),
                new(Tier.Challenger, 1, 13),
                new(Tier.Prospect, 4, 68),
                new(Tier.Elite, 3, 74),
                new(Tier.Master, 4, 76),
                new(Tier.Elite, 2, 48),
                new(Tier.Premier, 5, 99),
            ],
            Players: [],
            Futures:
            [
                new("ThatHomieGage", "S28", Tier.Challenger, 2),
                new("ThatHomieGage", "S28", Tier.Veteran, 2),
                new("ThatHomieGage", "S28", Tier.Challenger, 1),
            ]);

        var expected = string.Join("\n",
            "dyl receives:",
            "1st Round Challenger (13)",
            "2nd Round Elite (48)",
            "3rd Round Elite (74)",
            "4th Round Master (76)",
            "4th Round Prospect (68)",
            "5th Round Premier (99)",
            "6th Round Prospect (108)",
            "ThatHomieGage's S28 2nd Round Veteran",
            "ThatHomieGage's S28 1st Round Challenger",
            "ThatHomieGage's S28 2nd Round Challenger");

        Assert.Equal(expected, TradeText.RenderSide(side));
    }

    [Fact]
    public void ReproducesTheWorkedExample_ThatHomieGageSide()
    {
        var side = new TradeSide(
            ReceivingGm: "ThatHomieGage",
            Picks:
            [
                new(Tier.Contender, 6, 71),
                new(Tier.Prospect, 2, 35),
                new(Tier.Contender, 5, 50),
                new(Tier.Prospect, 5, 90),
            ],
            Players: [new("Astro Rikow!", "491861366001369109", "Aetherborn")],
            Futures: [new("dyl", "S28", Tier.Challenger, 1)]);

        var expected = string.Join("\n",
            "ThatHomieGage receives:",
            "2nd Round Prospect (35)",
            "5th Round Prospect (90)",
            "5th Round Contender (50)",
            "6th Round Contender (71)",
            // The mention leads so the message pings the player; the name follows in
            // brackets so the committee log stays readable.
            "<@491861366001369109> (Astro Rikow!) to Aetherborn",
            "dyl's S28 1st Round Challenger");

        Assert.Equal(expected, TradeText.RenderSide(side));
    }

    [Fact]
    public void WithinARound_HigherTierComesFirst()
    {
        // Round 5 lists Prospect (rank 7) before Contender (rank 8); round 4 lists Master
        // before Prospect. Highest tier first, per the examples.
        var side = new TradeSide("x",
            [new(Tier.Contender, 5, 50), new(Tier.Prospect, 5, 90)], [], []);

        var lines = TradeText.RenderSide(side).Split('\n');
        Assert.Equal("5th Round Prospect (90)", lines[1]);
        Assert.Equal("5th Round Contender (50)", lines[2]);
    }

    [Fact]
    public void SectionOrderIsPicksThenPlayersThenFutures()
    {
        var side = new TradeSide("gm",
            [new(Tier.Elite, 1, 5)],
            [new("Someone", "123", "Some Team")],
            [new("other", "S28", Tier.Elite, 1)]);

        var lines = TradeText.RenderSide(side).Split('\n');
        Assert.Equal("gm receives:", lines[0]);
        Assert.StartsWith("1st Round Elite", lines[1]);
        Assert.StartsWith("<@123> (Someone)", lines[2]);
        Assert.StartsWith("other's S28", lines[3]);
    }

    [Fact]
    public void PlayerWithNoDiscordId_OmitsTheMentionRatherThanPrintingEmptyBrackets()
    {
        // "<@> (Nameless)" would look like a broken mention in Discord.
        var side = new TradeSide("gm", [], [new("Nameless", null, "Some Team")], []);
        Assert.Equal("gm receives:\nNameless to Some Team", TradeText.RenderSide(side));
    }

    [Fact]
    public void PlayerLineLeadsWithTheMention_SoDiscordPingsThem()
    {
        var side = new TradeSide("gm", [], [new("Andrew", "2231", "Swordfish")], []);
        Assert.Equal("gm receives:\n<@2231> (Andrew) to Swordfish", TradeText.RenderSide(side));
    }

    [Fact]
    public void BuildJoinsBothSidesWithTheSeparator()
    {
        var a = new TradeSide("A", [new(Tier.Elite, 1, 1)], [], []);
        var b = new TradeSide("B", [new(Tier.Elite, 2, 30)], [], []);

        Assert.Equal(
            "A receives:\n1st Round Elite (1)\n---\nB receives:\n2nd Round Elite (30)",
            TradeText.Build(a, b));
    }
}
