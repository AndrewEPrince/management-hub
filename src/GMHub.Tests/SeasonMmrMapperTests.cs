using GMHub.Sync.Mappers;

namespace GMHub.Tests;

public sealed class SeasonMmrMapperTests
{
    private static IReadOnlyList<IReadOnlyList<string>> Grid(params string[] lines)
        => lines.Select(l => (IReadOnlyList<string>)l.Split('|').Select(c => c.Trim()).ToList()).ToList();

    [Fact]
    public void ReadsTheNewerLayout()
    {
        var (rows, warnings) = SeasonMmrMapper.Parse(Grid(
            "Active | RSC ID | Player Name | Team | Contract Length | Current MMR",
            "TRUE | RSC002620 | Instnt | Tempests | 2 | 1675",
            "TRUE | RSC000009 | Timbo | Glacier Mint | 2 | 1,675"));

        Assert.Empty(warnings);
        Assert.Equal(1675, rows.Single(r => r.RscId == "RSC002620").Mmr);
        Assert.Equal(1675, rows.Single(r => r.RscId == "RSC000009").Mmr);
    }

    [Fact]
    public void ReadsTheOlderLayout_AndSkipsPlayersWithNoMmrThatSeason()
    {
        var (rows, _) = SeasonMmrMapper.Parse(Grid(
            "Active/Returning | RSC Unique ID | Player Name | Team | Contract Length | Current MMR",
            "FALSE | RSC000001 | ObiJuanKenoi |  | 0",
            "FALSE | RSC000002 | Zenlos",
            "TRUE | Rsc002620 | Instnt | Basilisks | 2 | 1660",
            "TRUE | RSC000444 | Nobody |  | 0 | 0"));

        var only = Assert.Single(rows);
        Assert.Equal("RSC002620", only.RscId);   // upper-cased to match the player pool
        Assert.Equal(1660, only.Mmr);
    }

    [Fact]
    public void ATabWithoutTheColumns_IsSkippedWithAReason()
    {
        var (rows, warnings) = SeasonMmrMapper.Parse(Grid("Name | Team", "Instnt | Tempests"));

        Assert.Empty(rows);
        Assert.Single(warnings);
    }
}
