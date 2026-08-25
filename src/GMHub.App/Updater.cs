using System.Diagnostics;
using System.IO;
using System.Net.Http;
using GMHub.Sync;

namespace GMHub.App;

public sealed record UpdateApply(bool Ok, string? Problem);

/// <summary>
/// Downloads a release and hands it to <see cref="PackageInstaller"/> to install over this folder.
///
/// The install OVERLAYS rather than mirrors, so a tester's service-account.json and database
/// survive an update untouched. The rules for that live in PackageInstaller, where they are
/// tested; this class is the part that needs the running app — where it is installed, and
/// restarting into the new build.
/// </summary>
public static class Updater
{
    /// <summary>
    /// The certificate every genuine build is signed with. A download is refused unless its
    /// executable carries this exact thumbprint. See PackageInstaller.VerifyPublisher for why
    /// this check is the one that makes auto-update defensible.
    /// </summary>
    public const string ExpectedThumbprint = "47C61DBD521AD93DDDD224DABDD510E39EF50BC8";

    private static string InstallFolder => AppContext.BaseDirectory;

    private static string RunningExe => Path.Combine(InstallFolder, "GMHub.App.exe");

    /// <summary>Removes the executable retired by the previous update. Safe to call every start.</summary>
    public static void CleanUpPreviousUpdate() => PackageInstaller.CleanUpRetired(InstallFolder);

    public static async Task<UpdateApply> DownloadAndApplyAsync(
        string url, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var work = Path.Combine(Path.GetTempPath(), $"gmhub-update-{Guid.NewGuid():N}");
        var zipPath = Path.Combine(work, "release.zip");
        var unpacked = Path.Combine(work, "unpacked");

        try
        {
            Directory.CreateDirectory(work);

            progress?.Report("downloading…");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!response.IsSuccessStatusCode)
                    return new UpdateApply(false, $"Download failed ({(int)response.StatusCode}).");

                using var file = File.Create(zipPath);
                await response.Content.CopyToAsync(file, ct);
            }

            progress?.Report("unpacking…");
            PackageInstaller.Unpack(zipPath, unpacked);

            var payload = PackageInstaller.PayloadRoot(unpacked);
            var newExe = Path.Combine(payload, "GMHub.App.exe");
            if (!File.Exists(newExe))
                return new UpdateApply(false, "That package has no GMHub.App.exe in it.");

            progress?.Report("checking signature…");
            var signatureProblem = PackageInstaller.VerifyPublisher(newExe, ExpectedThumbprint);
            if (signatureProblem is not null) return new UpdateApply(false, signatureProblem);

            progress?.Report("installing…");
            var applyProblem = PackageInstaller.Overlay(payload, InstallFolder, RunningExe);
            if (applyProblem is not null) return new UpdateApply(false, applyProblem);

            return new UpdateApply(true, null);
        }
        catch (Exception ex)
        {
            return new UpdateApply(false, ex.Message);
        }
        finally
        {
            // Best effort: a leftover temp folder is untidy, a failed update is not.
            try { Directory.Delete(work, recursive: true); } catch { }
        }
    }

    /// <summary>Starts the newly installed build and closes this one.</summary>
    public static void RestartIntoNewBuild()
    {
        Process.Start(new ProcessStartInfo(RunningExe) { UseShellExecute = true });
        System.Windows.Application.Current.Shutdown();
    }
}
