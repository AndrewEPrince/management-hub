using GMHub.Sync;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// What an update is allowed to touch.
///
/// The requirement these exist for: a tester with their Google key sitting in the app folder must
/// be able to update without losing it. They cannot regenerate that key themselves, and a database
/// holds shortlists and tryout notes that exist in no sheet — so "the update deleted it" is not a
/// bug anyone can recover from. Every test below is a way that could happen.
/// </summary>
public class PackageInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "gmhub-installer-test-" + Guid.NewGuid().ToString("N"));

    private string Package => Path.Combine(_root, "package");
    private string Installed => Path.Combine(_root, "installed");

    public PackageInstallerTests()
    {
        Directory.CreateDirectory(Package);
        Directory.CreateDirectory(Installed);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void InPackage(string relative, string content) => Write(Package, relative, content);
    private void InInstalled(string relative, string content) => Write(Installed, relative, content);

    private static void Write(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private string ReadInstalled(string relative) => File.ReadAllText(Path.Combine(Installed, relative));
    private bool InstalledHas(string relative) => File.Exists(Path.Combine(Installed, relative));

    // ---- the requirement itself ----

    /// <summary>
    /// THE test. A tester's key is in the folder; an update runs; the key is still there, byte for
    /// byte. This is the user's stated requirement and the reason the installer overlays rather
    /// than replacing the folder.
    /// </summary>
    [Fact]
    public void AnUpdate_LeavesAServiceAccountKeyInTheFolderExactlyAsItWas()
    {
        const string theirKey = """{"type":"service_account","client_email":"theirs@x.iam.gserviceaccount.com"}""";
        InInstalled("service-account.json", theirKey);
        InPackage("GMHub.App.exe", "new build");

        var problem = PackageInstaller.Overlay(Package, Installed);

        Assert.Null(problem);
        Assert.Equal(theirKey, ReadInstalled("service-account.json"));
    }

    /// <summary>
    /// The subtler version: a package that CONTAINS a key must not overwrite the local one. The
    /// tester zip really does ship with a key in it, so this is not hypothetical — installing one
    /// over a tester who had swapped in their own would silently switch which account they sync as.
    /// </summary>
    [Fact]
    public void APackageCarryingItsOwnKey_StillDoesNotOverwriteTheLocalOne()
    {
        InInstalled("service-account.json", "MINE");
        InPackage("service-account.json", "THEIRS");
        InPackage("GMHub.App.exe", "new build");

        PackageInstaller.Overlay(Package, Installed);

        Assert.Equal("MINE", ReadInstalled("service-account.json"));
    }

    [Fact]
    public void ADatabaseIsNeverReplaced_BecauseItHoldsWorkThatExistsNowhereElse()
    {
        InInstalled("gmhub.db", "my shortlists and tryout notes");
        InInstalled("seed.db", "old seed");
        InPackage("gmhub.db", "blank");
        InPackage("seed.db", "fresh seed");

        PackageInstaller.Overlay(Package, Installed);

        Assert.Equal("my shortlists and tryout notes", ReadInstalled("gmhub.db"));
        Assert.Equal("old seed", ReadInstalled("seed.db"));
    }

    [Fact]
    public void ProtectedNames_AreMatchedRegardlessOfCase()
    {
        Assert.True(PackageInstaller.IsProtected("Service-Account.JSON"));
        Assert.True(PackageInstaller.IsProtected("GMHub.DB"));
        Assert.False(PackageInstaller.IsProtected("GMHub.App.exe"));
    }

    // ---- overlay, not mirror ----

    /// <summary>
    /// The distinction the whole design rests on. A mirroring updater deletes whatever is not in
    /// the package; this one only ever writes. Anything a tester put in the folder — notes, a
    /// shortcut, an exported CSV — is still there afterwards.
    /// </summary>
    [Fact]
    public void FilesTheUpdateDoesNotKnowAbout_AreLeftAlone()
    {
        InInstalled("my draft notes.txt", "round 3: take Rinny");
        InInstalled("logs/sync.log", "previous run");
        InPackage("GMHub.App.exe", "new build");

        PackageInstaller.Overlay(Package, Installed);

        Assert.Equal("round 3: take Rinny", ReadInstalled("my draft notes.txt"));
        Assert.Equal("previous run", ReadInstalled("logs/sync.log"));
    }

    [Fact]
    public void EverythingInThePackage_IsWritten_IncludingIntoSubfolders()
    {
        InInstalled("wwwroot/scripts/app.js", "old code");
        InPackage("GMHub.App.exe", "new build");
        InPackage("wwwroot/scripts/app.js", "new code");
        InPackage("wwwroot/scripts/brand-new.js", "added this release");

        var problem = PackageInstaller.Overlay(Package, Installed);

        Assert.Null(problem);
        Assert.Equal("new build", ReadInstalled("GMHub.App.exe"));
        Assert.Equal("new code", ReadInstalled("wwwroot/scripts/app.js"));
        Assert.Equal("added this release", ReadInstalled("wwwroot/scripts/brand-new.js"));
    }

    [Fact]
    public void InstallingIntoAFolderThatIsMissingSubdirectories_CreatesThem()
    {
        InPackage("wwwroot/styles/app.css", "body{}");

        var problem = PackageInstaller.Overlay(Package, Installed);

        Assert.Null(problem);
        Assert.Equal("body{}", ReadInstalled("wwwroot/styles/app.css"));
    }

    // ---- replacing the running executable ----

    /// <summary>
    /// Windows refuses to overwrite a running exe but allows renaming it. The installer moves it
    /// aside so the new one can be written; the retired copy is deleted on the next launch.
    /// </summary>
    [Fact]
    public void TheRunningExecutable_IsMovedAsideRatherThanOverwritten()
    {
        InInstalled("GMHub.App.exe", "the build that is running");
        InPackage("GMHub.App.exe", "the new build");
        var running = Path.Combine(Installed, "GMHub.App.exe");

        var problem = PackageInstaller.Overlay(Package, Installed, running);

        Assert.Null(problem);
        Assert.Equal("the new build", ReadInstalled("GMHub.App.exe"));
        Assert.Equal("the build that is running", ReadInstalled("GMHub.App.exe.old"));
    }

    /// <summary>
    /// A second update must not trip over the leftover from the first — File.Move onto an existing
    /// path throws, which would have failed the update with an unhelpful IO error.
    /// </summary>
    [Fact]
    public void ASecondUpdate_ReplacesTheRetiredCopyFromTheFirst()
    {
        InInstalled("GMHub.App.exe", "v2");
        InInstalled("GMHub.App.exe.old", "v1, left over");
        InPackage("GMHub.App.exe", "v3");
        var running = Path.Combine(Installed, "GMHub.App.exe");

        var problem = PackageInstaller.Overlay(Package, Installed, running);

        Assert.Null(problem);
        Assert.Equal("v3", ReadInstalled("GMHub.App.exe"));
        Assert.Equal("v2", ReadInstalled("GMHub.App.exe.old"));
    }

    [Fact]
    public void CleanUpRetired_RemovesTheOldBuildAndNothingElse()
    {
        InInstalled("GMHub.App.exe.old", "previous build");
        InInstalled("GMHub.App.exe", "current build");
        InInstalled("notes.txt", "keep me");

        PackageInstaller.CleanUpRetired(Installed);

        Assert.False(InstalledHas("GMHub.App.exe.old"));
        Assert.True(InstalledHas("GMHub.App.exe"));
        Assert.True(InstalledHas("notes.txt"));
    }

    [Fact]
    public void CleanUpRetired_OnAFolderThatDoesNotExist_DoesNotThrow()
    {
        // It runs on every launch, before anything else. Throwing here would mean the app
        // cannot start at all.
        PackageInstaller.CleanUpRetired(Path.Combine(_root, "nope"));
    }

    // ---- finding the payload ----

    [Fact]
    public void ThePayload_IsFoundInsideTheReleasesSingleFolder()
    {
        var unpacked = Path.Combine(_root, "unpacked");
        Directory.CreateDirectory(Path.Combine(unpacked, "GM Hub"));
        File.WriteAllText(Path.Combine(unpacked, "GM Hub", "GMHub.App.exe"), "x");

        Assert.Equal(Path.Combine(unpacked, "GM Hub"), PackageInstaller.PayloadRoot(unpacked));
    }

    [Fact]
    public void AFlatPackage_IsAlsoAccepted()
    {
        var unpacked = Path.Combine(_root, "flat");
        Directory.CreateDirectory(unpacked);
        File.WriteAllText(Path.Combine(unpacked, "GMHub.App.exe"), "x");

        Assert.Equal(unpacked, PackageInstaller.PayloadRoot(unpacked));
    }

    // ---- failure is reported, not swallowed ----

    /// <summary>
    /// A locked file must produce a message naming it. A silent partial install leaves someone
    /// with a half-updated folder and no idea why the app is behaving oddly.
    /// </summary>
    [Fact]
    public void AFileThatCannotBeWritten_IsReportedByName()
    {
        InInstalled("locked.dll", "original");
        InPackage("locked.dll", "replacement");

        using var hold = new FileStream(
            Path.Combine(Installed, "locked.dll"), FileMode.Open, FileAccess.Read, FileShare.None);

        var problem = PackageInstaller.Overlay(Package, Installed);

        Assert.NotNull(problem);
        Assert.Contains("locked.dll", problem);
    }
}
