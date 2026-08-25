namespace GMHub.Core.Domain;

/// <summary>
/// Gatekeeper for the only bridge method that reaches outside the app.
///
/// The host opens links with ShellExecute, which does not just open web pages — handed
/// "file:///C:/..." or "ms-settings:" or a local .exe path it launches them. The page that
/// calls this renders names and text pulled from league spreadsheets, so the URL must be
/// treated as untrusted input rather than as something the app authored: an allowlist here
/// is what keeps a bridge method from becoming a way to start arbitrary programs.
///
/// Scheme and host are both checked. Checking the host alone is not enough — "javascript:"
/// and "file:" URIs can carry a host-shaped fragment, and a scheme check alone would admit
/// any https address on the internet.
/// </summary>
public static class ExternalLink
{
    /// <summary>
    /// Exact host matches only. A suffix test would admit "discord.com.evil.test".
    ///
    /// github.com is here for one reason: the update notice opens the release page. It is not
    /// an invitation to widen this list — every entry is a host the app can be made to launch,
    /// so each one needs a reason of its own.
    /// </summary>
    private static readonly string[] AllowedHosts = ["discord.com", "github.com"];

    public static bool TryValidate(string? raw, out string safe)
    {
        safe = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)) return false;

        safe = uri.AbsoluteUri;
        return true;
    }

    /// <summary>
    /// Discord IDs are snowflakes — digits only. Building the URL from a validated id rather
    /// than letting the page hand over a whole string keeps the caller from smuggling a path
    /// or a query onto an allowlisted host.
    /// </summary>
    public static string? DiscordUserUrl(string? discordId)
        => !string.IsNullOrWhiteSpace(discordId)
           && discordId.Length is >= 5 and <= 25
           && discordId.All(char.IsAsciiDigit)
            ? $"https://discord.com/users/{discordId}"
            : null;
}
