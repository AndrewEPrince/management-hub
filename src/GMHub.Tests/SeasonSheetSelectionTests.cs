using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Which spreadsheet in the season folder is this season's record.
///
/// The folder holds more than one sheet per season. Alongside "S27 RSC SBV" the league publishes
/// "S27 Preseason RSC SBV", and both carry S27 in the title — so both were read and each stored
/// under the same season key, leaving whichever the folder listed last on screen as the season.
/// In practice that meant preseason exhibition games were being shown as the regular season.
/// </summary>
public class SeasonSheetSelectionTests
{
    [Theory]
    [InlineData("S27 RSC SBV", "S27")]
    [InlineData("S26 RSC SBV", "S26")]
    [InlineData("RSC S26 RPV", "S26")]
    [InlineData("RSCC S22 RPV", "S22")]
    public void ASeasonSheetIsReadAndNamedForItsSeason(string title, string expected)
    {
        Assert.False(SbvSheetMapper.IsExcludedTitle(title));
        Assert.Equal(expected, SbvSheetMapper.SeasonFromTitle(title));
    }

    /// <summary>
    /// Preseason is a real competition, just not this one. It is skipped rather than merged,
    /// because its games are not part of the season's record and storing them under the season's
    /// name overwrites the record with them.
    /// </summary>
    [Theory]
    [InlineData("S27 Preseason RSC SBV")]
    [InlineData("S27 PRESEASON RSC SBV")]
    [InlineData("RSC S27 preseason")]
    public void APreseasonSheetIsNotReadAsTheSeason(string title)
    {
        Assert.True(SbvSheetMapper.IsPreseasonTitle(title));
        Assert.True(SbvSheetMapper.IsExcludedTitle(title));
    }

    [Fact]
    public void APreseasonSkipIsDistinguishableFromATestCopy()
    {
        // Both are skipped, but they are skipped for different reasons and the sync says which.
        Assert.True(SbvSheetMapper.IsPreseasonTitle("S27 Preseason RSC SBV"));
        Assert.False(SbvSheetMapper.IsPreseasonTitle("Copy of S27 RSC SBV"));
        Assert.True(SbvSheetMapper.IsExcludedTitle("Copy of S27 RSC SBV"));
    }

    [Fact]
    public void TestCopiesAreStillExcluded()
    {
        Assert.True(SbvSheetMapper.IsExcludedTitle("S27 RSC SBV testing"));
        Assert.True(SbvSheetMapper.IsExcludedTitle("Copy of S26 RSC SBV"));
        Assert.True(SbvSheetMapper.IsExcludedTitle(""));
        Assert.True(SbvSheetMapper.IsExcludedTitle(null));
    }

    /// <summary>
    /// The season number has to come from a season token, not from any digits in the title —
    /// otherwise a sheet named for something else would be filed under a season.
    /// </summary>
    [Fact]
    public void ASheetWithNoSeasonInItsTitleIsNotASeasonSheet()
    {
        Assert.Null(SbvSheetMapper.SeasonFromTitle("Franchise Hub Copy V5"));
        Assert.Null(SbvSheetMapper.SeasonFromTitle("2.0 Tyrants of the Sea Draft Planner"));
    }
}
