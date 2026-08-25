using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;

namespace GMHub.Sync;

public sealed record InstallResult(bool Ok, string? Problem);

/// <summary>
/// Installs a downloaded release over an existing GM Hub folder.
///
/// THE RULE THIS IS BUILT AROUND: it OVERLAYS, it never mirrors. Every file in the new package is
/// written over the top; nothing already in the folder is deleted for not being in the package.
/// That is what keeps a tester's own files — above all a service-account.json sitting beside the
/// exe — intact through an update. A "delete the folder, then extract" updater would take the key
/// with it, and the key is the one thing a tester cannot get back on their own.
///
/// A short protected list is enforced on top of that, so even a package that somehow contained a
/// key or a database could not overwrite the local one.
///
/// This lives in GMHub.Sync rather than the WPF app on purpose: it is plain file I/O, and keeping
/// it out of the app means it can actually be tested. The app supplies the folder to install into.
/// </summary>
public static class PackageInstaller
{
    /// <summary>
    /// Never written by an update, whatever the package contains.
    ///
    /// service-account.json is a credential the tester was given separately and cannot regenerate.
    /// A database holds shortlists, tryout notes and planned lineups that exist nowhere else — the
    /// league sheets do not have them, so replacing one destroys work permanently.
    /// </summary>
    /// <remarks>
    /// These names are declared HERE, and AppConfig takes its copies from them, so the app and
    /// the thing protecting the app's files can never drift apart. Renaming the key file in one
    /// place and not the other would leave the update quietly deleting it.
    /// </remarks>
    public const string ServiceAccountFileName = "service-account.json";
    public const string DatabaseFileName = "gmhub.db";
    public const string SeedDbFileName = "seed.db";

    public static readonly string[] NeverOverwrite =
        [ServiceAccountFileName, DatabaseFileName, SeedDbFileName];

    /// <summary>Left behind by an update; removed on the next clean start.</summary>
    public const string RetiredSuffix = ".old";

    /// <summary>
    /// Copies every file in the package over the target folder, leaving everything else alone.
    /// </summary>
    /// <param name="runningExe">
    /// The executable currently running, if it lives in the target folder. Windows will not let a
    /// running exe be overwritten but WILL let it be renamed, so this one file is moved aside
    /// rather than replaced in place. Null when nothing in the target is running.
    /// </param>
    /// <returns>null on success, otherwise what could not be replaced and why.</returns>
    public static string? Overlay(string package, string target, string? runningExe = null)
    {
        foreach (var source in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(package, source);

            if (IsProtected(Path.GetFileName(relative))) continue;

            var destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            try
            {
                if (runningExe is not null
                    && File.Exists(destination)
                    && SamePath(destination, runningExe))
                {
                    var retired = destination + RetiredSuffix;
                    File.Delete(retired);
                    File.Move(destination, retired);
                }

                File.Copy(source, destination, overwrite: true);
            }
            catch (Exception ex)
            {
                return $"Could not replace {relative}: {ex.Message}. "
                    + "Close GM Hub and try again, or download the release by hand.";
            }
        }

        return null;
    }

    public static bool IsProtected(string fileName)
        => NeverOverwrite.Contains(fileName, StringComparer.OrdinalIgnoreCase);

    private static bool SamePath(string a, string b)
        => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Deletes executables retired by a previous update. Safe to call every start: they only exist
    /// in the window between an update and the next launch.
    /// </summary>
    public static void CleanUpRetired(string folder)
    {
        try
        {
            foreach (var stale in Directory.EnumerateFiles(
                folder, "*" + RetiredSuffix, SearchOption.TopDirectoryOnly))
            {
                try { File.Delete(stale); } catch { /* still locked; the next start gets it */ }
            }
        }
        catch { /* unreadable folder is not worth failing a launch over */ }
    }

    /// <summary>
    /// Confirms a downloaded executable is signed by the certificate GM Hub is signed with.
    ///
    /// This is the part that matters most. Without it, anything able to answer the download URL
    /// could hand the app a replacement executable and the app would run it — on a machine holding
    /// a Google credential with read access to every league sheet. Verifying the publisher is what
    /// makes "download and run" defensible at all.
    /// </summary>
    /// <returns>null when the file is genuinely ours, otherwise why it was refused.</returns>
    [SupportedOSPlatform("windows")]
    public static string? VerifyPublisher(string exePath, string expectedThumbprint)
    {
        try
        {
            // The chain is NOT required to validate: the certificate is self-signed, so on a
            // machine that has not trusted it the chain legitimately fails. What matters is that
            // the file is signed by the exact certificate we sign with — which the thumbprint
            // establishes on its own.
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(exePath));

            return string.Equals(cert.Thumbprint, expectedThumbprint, StringComparison.OrdinalIgnoreCase)
                ? null
                : $"That download is signed by someone else ({cert.Subject}) — refusing to install it.";
        }
        catch (Exception ex)
        {
            return "That download is not signed, so it could be anyone's build — "
                + $"refusing to install it. ({ex.Message})";
        }
    }

    /// <summary>
    /// Finds the payload inside an unpacked release. The zip contains a single "GM Hub" folder
    /// with the build inside it, but tolerating a flat zip costs one line and saves a failed
    /// update if the packaging ever changes.
    /// </summary>
    public static string PayloadRoot(string unpacked)
        => File.Exists(Path.Combine(unpacked, "GMHub.App.exe"))
            ? unpacked
            : Directory.EnumerateDirectories(unpacked).FirstOrDefault() ?? unpacked;

    public static void Unpack(string zipPath, string into) => ZipFile.ExtractToDirectory(zipPath, into);
}
