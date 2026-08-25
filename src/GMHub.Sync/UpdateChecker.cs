using System.Net.Http.Headers;
using System.Text.Json;

namespace GMHub.Sync;

/// <param name="Available">True only when the release is genuinely NEWER than what is running.</param>
/// <param name="Notes">The release body, so a tester can see what changed before downloading.</param>
/// <param name="Url">The release PAGE, for reading about it.</param>
/// <param name="DownloadUrl">
/// The .zip asset itself, which is what the updater fetches. Null when a release has no zip
/// attached — a release exists but there is nothing to install, and offering to install
/// nothing is worse than saying so.
/// </param>
public sealed record UpdateCheck(
    bool Available, string? Latest, string Current, string? Url, string? Notes, string? Problem,
    string? DownloadUrl = null, string? AssetName = null);

/// <summary>
/// Asks GitHub whether a newer release has been published.
///
/// It only ever REPORTS — it does not download or install anything. Silently replacing an
/// executable on someone's machine is a much larger promise than this needs to make, and a
/// half-applied update to a tool holding a GM's planning data is worse than an out-of-date one.
/// The user gets a version, what changed, and a link.
/// </summary>
public static class UpdateChecker
{
    /// <summary>
    /// GitHub rejects API calls without a User-Agent, and shared static HttpClient avoids the
    /// socket exhaustion a per-call client causes.
    /// </summary>
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GMHub", "1.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <param name="repo">"owner/name".</param>
    public static async Task<UpdateCheck> CheckAsync(
        string repo, string currentVersion, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(repo) || !repo.Contains('/'))
            return new UpdateCheck(false, null, currentVersion, null, null, "No update repository configured.");

        try
        {
            using var response = await Http.GetAsync(
                $"https://api.github.com/repos/{repo}/releases/latest", ct).ConfigureAwait(false);

            // A repo with no releases yet answers 404. That is a normal state before the first
            // release, not a fault, so it must not be reported as a broken update check.
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheck(false, null, currentVersion, null, null, null);

            if (!response.IsSuccessStatusCode)
                return new UpdateCheck(false, null, currentVersion, null, null,
                    $"GitHub said {(int)response.StatusCode}.");

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var root = json.RootElement;

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var url = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            var notes = root.TryGetProperty("body", out var b) ? b.GetString() : null;

            // The first .zip asset. A release can carry several files; only the package is
            // installable, and picking by extension avoids trying to install a readme.
            string? download = null, assetName = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                    if (name is null || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;

                    // A package bundling the Google key is for named testers, handed over
                    // directly. It should never be what an auto-update pulls down.
                    if (name.Contains("WITH-KEY", StringComparison.OrdinalIgnoreCase)) continue;

                    download = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                    assetName = name;
                    break;
                }
            }

            return new UpdateCheck(
                IsNewer(tag, currentVersion), Normalise(tag), currentVersion, url, notes, null,
                download, assetName);
        }
        catch (Exception ex)
        {
            // Offline is the common case and must never be fatal — this runs at startup.
            return new UpdateCheck(false, null, currentVersion, null, null, ex.Message);
        }
    }

    /// <summary>
    /// Compares release tags as versions, not as text. "v0.10.0" is newer than "v0.9.0" even
    /// though it sorts earlier alphabetically, which is exactly the comparison a string test
    /// gets wrong — and gets wrong silently, by never offering an update.
    /// </summary>
    public static bool IsNewer(string? tag, string? current)
    {
        var latest = Parse(Normalise(tag));
        var running = Parse(current);
        return latest is not null && running is not null && latest > running;
    }

    /// <summary>Tags are conventionally written "v1.2.3"; the version underneath is what matters.</summary>
    public static string? Normalise(string? tag)
        => string.IsNullOrWhiteSpace(tag) ? null : tag.Trim().TrimStart('v', 'V');

    private static Version? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // Trailing suffixes like "-beta" are not part of a Version; compare the numbers before it.
        var numeric = new string(text.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
        return Version.TryParse(numeric.Contains('.') ? numeric : $"{numeric}.0", out var v) ? v : null;
    }
}
