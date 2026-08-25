using GMHub.Sync;
using Xunit;

namespace GMHub.Tests;

public class UpdateCheckerTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("V1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("  v0.2.0  ", "0.2.0")]
    [InlineData(null, null)]
    [InlineData("", null)]
    public void Normalise_StripsTheTagPrefix(string? tag, string? expected)
        => Assert.Equal(expected, UpdateChecker.Normalise(tag));

    [Theory]
    [InlineData("v0.3.0", "0.2.0")]
    [InlineData("v1.0.0", "0.9.9")]
    [InlineData("v0.2.1", "0.2.0")]
    public void IsNewer_SpotsAnActualUpgrade(string tag, string current)
        => Assert.True(UpdateChecker.IsNewer(tag, current));

    [Theory]
    [InlineData("v0.2.0", "0.2.0")]   // same
    [InlineData("v0.1.0", "0.2.0")]   // older release than what is running
    [InlineData("v0.2.0", "0.3.0")]   // a dev build ahead of the last release
    public void IsNewer_DoesNotNagWhenThereIsNothingToUpgradeTo(string tag, string current)
        => Assert.False(UpdateChecker.IsNewer(tag, current));

    /// <summary>
    /// The comparison a string test gets wrong, and gets wrong SILENTLY — "v0.10.0" sorts
    /// before "v0.9.0" alphabetically, so a text comparison would simply never offer the
    /// update and nobody would notice until someone asked why they were on an old build.
    /// </summary>
    [Fact]
    public void IsNewer_ComparesVersionsNumericallyNotAlphabetically()
    {
        Assert.True(UpdateChecker.IsNewer("v0.10.0", "0.9.0"));
        Assert.True(UpdateChecker.IsNewer("v1.10.0", "1.9.0"));
        Assert.False(UpdateChecker.IsNewer("v0.9.0", "0.10.0"));
        Assert.True(String.CompareOrdinal("v0.10.0", "v0.9.0") < 0);   // why the naive test fails
    }

    [Theory]
    [InlineData("v0.3.0-beta", "0.2.0", true)]
    [InlineData("v0.2.0-rc1", "0.2.0", false)]
    public void IsNewer_ComparesTheNumbersBeforeAnySuffix(string tag, string current, bool expected)
        => Assert.Equal(expected, UpdateChecker.IsNewer(tag, current));

    [Theory]
    [InlineData("not-a-version", "0.2.0")]
    [InlineData("v", "0.2.0")]
    [InlineData(null, "0.2.0")]
    [InlineData("v0.3.0", null)]
    public void IsNewer_TreatsAnUnreadableVersionAsNoUpdate(string? tag, string? current)
        => Assert.False(UpdateChecker.IsNewer(tag, current));

    [Fact]
    public async Task CheckAsync_WithNoRepositoryConfigured_SaysSoRatherThanCallingOut()
    {
        var result = await UpdateChecker.CheckAsync("", "0.2.0");

        Assert.False(result.Available);
        Assert.Equal("0.2.0", result.Current);
        Assert.Contains("No update repository", result.Problem);
    }

    [Fact]
    public async Task CheckAsync_WithAMalformedRepository_DoesNotThrow()
    {
        var result = await UpdateChecker.CheckAsync("not-owner-slash-name", "0.2.0");
        Assert.False(result.Available);
        Assert.NotNull(result.Problem);
    }
}
