using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using GMHub.Sync;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// The gate that decides whether a downloaded executable is allowed to replace the running one.
///
/// This is the highest-stakes check in the app. Without it, anything that can answer the download
/// URL — a hijacked release, a tampered mirror, a machine on a hostile network — could hand GM Hub
/// a replacement executable, which it would then install and run on a machine holding a Google
/// credential with read access to every league sheet.
/// </summary>
[SupportedOSPlatform("windows")]
public class PublisherVerificationTests
{
    private const string OurThumbprint = "47C61DBD521AD93DDDD224DABDD510E39EF50BC8";

    /// <summary>A Windows system binary — signed, but signed by Microsoft, not by us.</summary>
    private static string SomeoneElsesSignedBinary =>
        Path.Combine(Environment.SystemDirectory, "notepad.exe");

    private static string? ThumbprintOf(string path)
    {
        try
        {
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            return cert.Thumbprint;
        }
        catch { return null; }
    }

    [Fact]
    public void AnUnsignedFile_IsRefused()
    {
        var path = Path.Combine(Path.GetTempPath(), $"unsigned-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, "this is not a signed executable");

        try
        {
            var problem = PackageInstaller.VerifyPublisher(path, OurThumbprint);

            Assert.NotNull(problem);
            Assert.Contains("not signed", problem);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AMissingFile_IsRefusedRatherThanThrowing()
    {
        var problem = PackageInstaller.VerifyPublisher(
            Path.Combine(Path.GetTempPath(), $"absent-{Guid.NewGuid():N}.exe"), OurThumbprint);

        Assert.NotNull(problem);
    }

    /// <summary>
    /// The attack this exists to stop: a genuinely, validly signed executable — just signed by
    /// somebody else. A check that only asked "is this signed?" would accept it.
    /// </summary>
    [Fact]
    public void AValidlySignedBinaryFromAnotherPublisher_IsRefused()
    {
        var other = SomeoneElsesSignedBinary;
        if (ThumbprintOf(other) is null) return;   // unsigned on this machine; nothing to prove here

        var problem = PackageInstaller.VerifyPublisher(other, OurThumbprint);

        Assert.NotNull(problem);
        Assert.Contains("signed by someone else", problem);
    }

    /// <summary>
    /// And the other direction — that it is not simply refusing everything. A check that always
    /// said no would pass every test above while making the updater permanently useless.
    /// </summary>
    [Fact]
    public void AFileSignedByTheExpectedCertificate_IsAccepted()
    {
        var signed = SomeoneElsesSignedBinary;
        var itsOwnThumbprint = ThumbprintOf(signed);
        if (itsOwnThumbprint is null) return;

        Assert.Null(PackageInstaller.VerifyPublisher(signed, itsOwnThumbprint));
    }

    /// <summary>
    /// The real thing: the pinned thumbprint must match the certificate our own packaged build is
    /// actually signed with. A wrong constant here is invisible — everything compiles, every other
    /// test passes, and every update is silently refused forever.
    ///
    /// Only runs where a packaged build exists (it is not committed), so this passes locally after
    /// build-alpha.ps1 and stays quiet elsewhere.
    /// </summary>
    [Fact]
    public void OurOwnPackagedBuild_IsAcceptedByThePinnedThumbprint()
    {
        var packaged = RepoFile(Path.Combine("artifacts", "alpha", "GM Hub", "GMHub.App.exe"));
        if (packaged is null) return;

        Assert.Null(PackageInstaller.VerifyPublisher(packaged, OurThumbprint));
    }

    /// <summary>Walks up from the test binary to find a path in the repo, or null if absent.</summary>
    private static string? RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>
    /// Thumbprints are conventionally written uppercase, but a hand-copied one may not be, and a
    /// case-sensitive compare would refuse every update for a reason nobody could see.
    /// </summary>
    [Fact]
    public void TheComparison_IsNotCaseSensitive()
    {
        var signed = SomeoneElsesSignedBinary;
        var itsOwnThumbprint = ThumbprintOf(signed);
        if (itsOwnThumbprint is null) return;

        Assert.Null(PackageInstaller.VerifyPublisher(signed, itsOwnThumbprint.ToLowerInvariant()));
    }
}
