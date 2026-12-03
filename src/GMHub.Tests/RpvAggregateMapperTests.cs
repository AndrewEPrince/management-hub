using GMHub.Core.Domain;
using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// IDR and RPV come from the "Aggregate RPV" tab. The headings below are the sheet's own,
/// including its two GP columns.
/// </summary>
public class RpvAggregateMapperTests
{
    private static readonly string[] Header =
        ["Tier", "RSC ID", "Name", "Team(s)", "Conference", "SBV", "GP", "IDR", "RPV", "GP"];

    private static IReadOnlyList<IReadOnlyList<string>> Grid(params string[][] rows) => [Header, .. rows];

    [Fact]
    public void ReadsIdrAndRpv_ByTheirHeadings()
    {
        var (rows, warnings) = RpvAggregateMapper.Parse(Grid(
            ["Premier", "RSC015059", "Knippa", "Nue", "Solar", "59.64", "52", "71.9", "65.8", "52"]));

        var row = Assert.Single(rows);
        Assert.Equal("RSC015059", row.RscId);
        Assert.Equal(Tier.Premier, row.Tier);
        Assert.Equal(71.9, row.Idr);
        Assert.Equal(65.8, row.Rpv);
        Assert.Equal(59.64, row.Sbv);   // the same tab gives SBV for that tier
        Assert.Empty(warnings);
    }

    /// <summary>Found by name, so a column moved or added does not put SBV under IDR.</summary>
    [Fact]
    public void FindsTheColumnsWhereverTheySit()
    {
        IReadOnlyList<IReadOnlyList<string>> grid =
        [
            ["RPV", "Something new", "Tier", "IDR", "RSC ID"],
            ["65.8", "x", "Elite", "71.9", "rsc000001"],
        ];

        var row = Assert.Single(RpvAggregateMapper.Parse(grid).Rows);

        Assert.Equal((71.9, 65.8), (row.Idr, row.Rpv));
        Assert.Equal("RSC000001", row.RscId);
    }

    /// <summary>A player in two tiers has a rating in each, and both are kept.</summary>
    [Fact]
    public void APlayerInTwoTiers_HasARowForEach()
    {
        var (rows, _) = RpvAggregateMapper.Parse(Grid(
            ["Elite", "RSC1", "A", "Kirin", "Solar", "50", "29", "60.0", "55.0", "29"],
            ["Veteran", "RSC1", "A", "Kitsune", "Solar", "70", "1", "90.0", "80.0", "1"]));

        Assert.Equal([Tier.Elite, Tier.Veteran], rows.Select(r => r.Tier).ToArray());
    }

    [Fact]
    public void RowsWithNoRating_NoPlayer_OrNoRealTier_AreLeftOut()
    {
        var (rows, _) = RpvAggregateMapper.Parse(Grid(
            ["Elite", "RSC1", "A", "Kirin", "Solar", "", "0", "", "", "0"],
            ["Elite", "", "", "", "", "", "", "70", "70", ""],
            ["Platinum", "RSC2", "B", "X", "Solar", "50", "9", "70", "70", "9"]));

        Assert.Empty(rows);
    }

    [Fact]
    public void ASheetWithoutTheColumns_IsSkippedAndSaysSo()
    {
        IReadOnlyList<IReadOnlyList<string>> grid = [["Tier", "RSC ID", "SBV"], ["Elite", "RSC1", "50"]];

        var (rows, warnings) = RpvAggregateMapper.Parse(grid);

        Assert.Empty(rows);
        Assert.Contains("IDR/RPV", Assert.Single(warnings));
    }
}
