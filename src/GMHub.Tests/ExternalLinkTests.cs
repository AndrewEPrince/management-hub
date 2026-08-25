using GMHub.Core.Domain;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// This is the boundary between a web page rendering league-sourced text and ShellExecute,
/// which launches whatever it is handed. The rejection cases matter more than the happy one.
/// </summary>
public class ExternalLinkTests
{
    [Fact]
    public void DiscordUserUrl_BuildsTheProfileLinkFromASnowflake()
        => Assert.Equal("https://discord.com/users/369191068945612811",
            ExternalLink.DiscordUserUrl("369191068945612811"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-snowflake")]
    [InlineData("123")]                                  // too short to be a real id
    [InlineData("36919106894561181136919106894561811")]  // too long
    [InlineData("369191068945612811/../../evil")]        // path traversal onto a good host
    [InlineData("369191068945612811?x=1")]
    [InlineData("36919106894561 811")]
    [InlineData("٣٦٩١٩١٠٦٨")]                            // non-ASCII digits still parse as digits
    public void DiscordUserUrl_RefusesAnythingThatIsNotPlainAsciiDigits(string? id)
        => Assert.Null(ExternalLink.DiscordUserUrl(id));

    [Fact]
    public void TryValidate_AcceptsAnHttpsDiscordUrl()
    {
        Assert.True(ExternalLink.TryValidate("https://discord.com/users/123456789", out var safe));
        Assert.Equal("https://discord.com/users/123456789", safe);
    }

    [Theory]
    [InlineData("http://discord.com/users/1")]           // plain http
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    [InlineData("ms-settings:")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://discord.com.evil.test/users/1")] // suffix, not the real host
    [InlineData("https://evil.test/discord.com/users/1")]
    [InlineData("https://docs.google.com/spreadsheets/d/abc")]
    [InlineData("")]
    [InlineData(null)]
    public void TryValidate_RefusesAnythingOffTheAllowlist(string? url)
    {
        Assert.False(ExternalLink.TryValidate(url, out var safe));
        Assert.Equal(string.Empty, safe);
    }

    /// <summary>Added for the update notice, which opens a release page.</summary>
    [Fact]
    public void TryValidate_AcceptsAGitHubReleasePage()
        => Assert.True(ExternalLink.TryValidate(
            "https://github.com/AndrewEPrince/gm-hub/releases/tag/v0.2.0", out _));

    /// <summary>Allowing github.com must not allow anything that merely looks like it.</summary>
    [Theory]
    [InlineData("https://github.com.evil.test/gm-hub")]
    [InlineData("https://raw.githubusercontent.com/x")]
    [InlineData("https://gist.github.com/x")]
    [InlineData("http://github.com/x")]
    public void TryValidate_StillRefusesLookalikesAndSubdomains(string url)
        => Assert.False(ExternalLink.TryValidate(url, out _));

    [Fact]
    public void TryValidate_MatchesTheHostCaseInsensitively()
        => Assert.True(ExternalLink.TryValidate("https://DISCORD.COM/users/1", out _));
}
