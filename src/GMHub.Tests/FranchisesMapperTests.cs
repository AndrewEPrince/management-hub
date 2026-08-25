using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

public class FranchisesMapperTests
{
    // Verbatim from the live Franchises tab (Contracts/Tier Maker spreadsheet).
    private static readonly string[][] Grid =
    [
        ["Franchise", "GM", "Prefix"],
        ["Dwarf Haven", "Gama The Dwarf", "DWF"],
        ["Shell Corp", "FerrisCrueller", "SCO"],
        ["Art Club", "Irishhhh", "ART"],
        ["Inconveniences", "CarnageWolfBite", "INC"],
        ["D20", "ThatHomieGage", "D20"],
    ];

    [Fact]
    public void Parse_KeepsFranchiseNameAndGmNameDistinct()
    {
        var (franchises, warnings) = FranchisesMapper.Parse(Grid);

        Assert.Empty(warnings);
        Assert.Equal(5, franchises.Count);

        var artClub = franchises.Single(f => f.FranchiseName == "Art Club");
        Assert.Equal("Irishhhh", artClub.GmDisplayName);
        Assert.Equal("ART", artClub.Prefix);

        // The franchise name and GM name must never collapse into the same field —
        // that conflation is exactly the bug this mapper exists to prevent.
        Assert.DoesNotContain(franchises, f => f.FranchiseName == f.GmDisplayName);
    }

    [Fact]
    public void Parse_SkipsRowsMissingEitherName()
    {
        var grid = new List<string[]>(Grid) { new[] { "Orphan Franchise", "" } };
        var (franchises, warnings) = FranchisesMapper.Parse(grid);

        Assert.Equal(5, franchises.Count);
        Assert.Single(warnings);
    }
}
