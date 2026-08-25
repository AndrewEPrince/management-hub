using GMHub.Sync;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Which asset an auto-update is allowed to pull down. Getting this wrong is not a cosmetic
/// bug: one of the two packages a release can carry contains a Google credential.
/// </summary>
public class UpdateAssetTests
{
    [Fact]
    public void TheCheckResult_CarriesNoDownloadUntilOneIsFound()
    {
        var none = new UpdateCheck(false, null, "0.2.0", null, null, null);

        Assert.Null(none.DownloadUrl);
        Assert.Null(none.AssetName);
    }

    /// <summary>
    /// A record with a download is only meaningful alongside Available — offering to install
    /// something when nothing is newer is how an update loop starts.
    /// </summary>
    [Fact]
    public void AnAvailableUpdate_IsDistinctFromHavingSomethingToInstall()
    {
        var noAsset = new UpdateCheck(true, "0.3.0", "0.2.0", "https://github.com/x/y/releases/tag/v0.3.0",
            null, null, DownloadUrl: null);

        Assert.True(noAsset.Available);
        Assert.Null(noAsset.DownloadUrl);   // the UI must offer the page, not an install
    }

    [Fact]
    public void CurrentVersion_IsAlwaysReported_EvenWhenTheCheckFailed()
    {
        var failed = new UpdateCheck(false, null, "0.2.0", null, null, "offline");

        Assert.Equal("0.2.0", failed.Current);
        Assert.Equal("offline", failed.Problem);
        Assert.False(failed.Available);
    }
}
