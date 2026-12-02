using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GMHub.App;

public sealed record DiscordUser(string Id, string Name);

/// <summary>
/// "Log in with Discord", for knowing who is using this copy of the app.
///
/// The app only wants to learn WHO you are, once. So it asks Discord for the <c>identify</c>
/// scope alone, reads your id and name, and then throws the access token away — nothing that
/// could act as you is ever written to disk. Staying logged in is just the app remembering
/// the id and name it was told.
///
/// The flow is the standard one for a desktop app: the system browser opens Discord's own
/// login page, and Discord sends the result back to a listener on this machine. There is no
/// client secret in it (PKCE proves the reply belongs to the request instead), because a
/// secret shipped inside a desktop app is not a secret.
/// </summary>
public static class DiscordLogin
{
    /// <summary>
    /// The GM Hub Discord application. A client id is public by design — it appears in the
    /// address bar of every login — so it is built in rather than configured. It identifies
    /// the application, not anyone using it, and grants nothing without a person approving the
    /// login in their own browser. (The client SECRET is the private half, and this flow
    /// deliberately never uses one.)
    /// </summary>
    public const string ClientId = "1577624993041350697";

    /// <summary>Must be registered, exactly, as a redirect on the Discord application.</summary>
    public const string RedirectUri = "http://localhost:53682/callback";

    /// <summary>What the listener binds to: the whole port, so the path needs no exact match.</summary>
    private const string ListenPrefix = "http://localhost:53682/";

    private static readonly HttpClient Http = new();

    public static async Task<DiscordUser> LoginAsync(string clientId, CancellationToken ct)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));

        using var listener = new HttpListener();
        listener.Prefixes.Add(ListenPrefix);
        try
        {
            listener.Start();
        }
        catch (HttpListenerException ex)
        {
            throw new InvalidOperationException(
                "Could not listen for Discord's reply on port 53682 — something else is using it.", ex);
        }

        var authorize = "https://discord.com/oauth2/authorize"
            + $"?client_id={Uri.EscapeDataString(clientId)}"
            + "&response_type=code&scope=identify&prompt=consent"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}"
            + $"&state={state}&code_challenge={challenge}&code_challenge_method=S256";
        Process.Start(new ProcessStartInfo(authorize) { UseShellExecute = true });

        // Someone who closes the browser tab would otherwise leave this waiting forever.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));

        HttpListenerContext context;
        try
        {
            // Browsers also ask the same port for a favicon; only the callback is the reply.
            while (true)
            {
                context = await listener.GetContextAsync().WaitAsync(timeout.Token);
                if (context.Request.Url?.AbsolutePath.TrimEnd('/') == "/callback") break;
                context.Response.StatusCode = 404;
                context.Response.Close();
            }
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException("Login timed out — the Discord page was not completed.");
        }

        var query = context.Request.QueryString;
        var ok = query["error"] is null && query["code"] is not null && query["state"] == state;
        await Reply(context, ok
            ? "You're logged in. You can close this tab and go back to GM Hub."
            : "Login did not complete. You can close this tab and try again from GM Hub.");

        if (query["error"] is { } error)
            throw new InvalidOperationException(error == "access_denied" ? "Login was cancelled." : $"Discord said: {error}");
        // A reply carrying a different state was not started by this login, so it is refused.
        if (!ok) throw new InvalidOperationException("Discord's reply did not match this login attempt.");

        using var tokenResponse = await Http.PostAsync("https://discord.com/api/oauth2/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["grant_type"] = "authorization_code",
                ["code"] = query["code"]!,
                ["redirect_uri"] = RedirectUri,
                ["code_verifier"] = verifier,
            }), ct);
        if (!tokenResponse.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Discord refused the login ({(int)tokenResponse.StatusCode}). Check that the application has "
                + "\"Public Client\" switched on and the redirect set to " + RedirectUri);

        using var tokenJson = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(ct));
        var token = tokenJson.RootElement.GetProperty("access_token").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/users/@me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var userResponse = await Http.SendAsync(request, ct);
        userResponse.EnsureSuccessStatusCode();

        using var userJson = JsonDocument.Parse(await userResponse.Content.ReadAsStringAsync(ct));
        var user = userJson.RootElement;
        var id = user.GetProperty("id").GetString()!;
        // The display name people actually see in Discord, falling back to the account name.
        var name = user.TryGetProperty("global_name", out var g) && g.ValueKind == JsonValueKind.String
            ? g.GetString()! : user.GetProperty("username").GetString()!;

        // The token has done its one job. Revoke it rather than leave it valid for a week.
        try
        {
            using var _ = await Http.PostAsync("https://discord.com/api/oauth2/token/revoke",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId, ["token"] = token,
                }), ct);
        }
        catch (HttpRequestException) { /* it expires on its own; not worth failing a login over */ }

        return new DiscordUser(id, name);
    }

    private static async Task Reply(HttpListenerContext context, string message)
    {
        var html = "<!doctype html><meta charset=\"utf-8\"><title>GM Hub</title>"
            + "<body style=\"font-family:Arial,sans-serif;background:#0d1013;color:#e7ebee;padding:40px\">"
            + $"<p>{WebUtility.HtmlEncode(message)}</p></body>";
        var bytes = Encoding.UTF8.GetBytes(html);
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
