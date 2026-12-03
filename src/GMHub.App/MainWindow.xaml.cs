using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using GMHub.App.Bridge;
using GMHub.Core.Domain;
using GMHub.Data;
using GMHub.Data.Repositories;
using GMHub.Sync;
using Microsoft.Data.Sqlite;

namespace GMHub.App;

/// <summary>
/// The desktop host: a window with a WebView in it. What the pages can ask for lives in
/// <see cref="HubApi"/>, shared with the GM Hub Server. This class carries messages between
/// the WebView and that, and adds the handful of things only a desktop app can do.
/// </summary>
public partial class MainWindow : Window
{
    private const string VirtualHostName = "gmhub.app";
    private readonly HubApi _api;
    private readonly WebMessageRouter _router;

    private readonly SyncScheduler _sync;
    private readonly CancellationTokenSource _shutdown = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public MainWindow()
    {
        InitializeComponent();
        AppConfig.EnsureAppDataDirExists();
        // Both run before anything reads them: files shipped alongside the exe become this
        // user's key and starting database. The seed must land before migrations, so an older
        // seed gets upgraded rather than used as-is.
        // Before anything else: clear the executable an earlier update retired. It can only be
        // deleted once it is no longer running, which means the launch after the update.
        Updater.CleanUpPreviousUpdate();

        AppConfig.AdoptKeyBesideExecutable();
        AppConfig.AdoptSeedDbIfNoDatabaseYet();
        DbInitializer.Initialize(AppConfig.ConnectionString);

        _api = new HubApi(PushEvent) { Shutdown = _shutdown.Token };
        _router = _api.Router;
        _sync = _api.Sync;

        RegisterHostHandlers();
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _shutdown.Cancel();
    }

    /// <summary>The requests only the desktop app can answer. Everything else is HubApi's.</summary>
    private void RegisterHostHandlers()
    {
        _router.On("updates.apply", async args =>
        {
            var check = await UpdateChecker.CheckAsync(AppConfig.UpdateRepo, AppConfig.CurrentVersion);
            if (!check.Available || string.IsNullOrWhiteSpace(check.DownloadUrl))
                return new { ok = false, problem = "Nothing to install." };

            var progress = new Progress<string>(s => PushEvent("updates.progress", new { stage = s }));
            var applied = await Updater.DownloadAndApplyAsync(check.DownloadUrl!, progress);

            if (applied.Ok)
            {
                // Restart on the UI thread once the page has been told, so the notice can change
                // to "restarting" rather than the window simply vanishing mid-click.
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(600);
                    Updater.RestartIntoNewBuild();
                });
            }

            return new { ok = applied.Ok, problem = applied.Problem, version = check.Latest };
        });

        _router.On("auth.login", async _ =>
        {
            // No connection is held open while the browser is: this can take minutes.
            var user = await DiscordLogin.LoginAsync(DiscordLogin.ClientId, CancellationToken.None);

            using var db = new SqliteConnection(AppConfig.ConnectionString);
            db.Open();
            // Only the id and name are kept. That is the whole of "staying logged in": the app
            // remembers who it was told you are until you log out.
            SettingsRepository.Set(db, HubApi.DiscordUserIdKey, user.Id);
            SettingsRepository.Set(db, HubApi.DiscordUserNameKey, user.Name);
            LonglistRepository.NameScout(db, user.Id, user.Name);
            LonglistRepository.ClaimLocalRatings(db, user.Id);
            return HubApi.AuthState(db);
        });

        // Opens a link in the user's real browser rather than inside the WebView. Navigating
        // the WebView itself would replace the app with a web page and leave no way back —
        // there is no chrome, no back button, nothing but the page.
        _router.On("shell.openDiscordUser", args =>
        {
            var discordId = args.GetProperty("discordId").GetString();
            var url = ExternalLink.DiscordUserUrl(discordId);
            if (url is null || !ExternalLink.TryValidate(url, out var safe))
                return Task.FromResult<object?>(new { opened = false });

            Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true });
            return Task.FromResult<object?>(new { opened = true });
        });

        _router.On("settings.pickCredential", _ =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Pick the league's Google service-account key",
                Filter = "Service account key (*.json)|*.json|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
                return Task.FromResult<object?>(HubApi.CredentialState("cancelled"));

            if (!AppConfig.LooksLikeServiceAccountKey(dialog.FileName, out var problem))
                return Task.FromResult<object?>(HubApi.CredentialState(problem));

            try
            {
                AppConfig.EnsureAppDataDirExists();
                File.Copy(dialog.FileName, AppConfig.ServiceAccountKeyPath, overwrite: true);
            }
            catch (Exception ex)
            {
                return Task.FromResult<object?>(HubApi.CredentialState($"Could not save the key: {ex.Message}"));
            }

            return Task.FromResult<object?>(HubApi.CredentialState());
        });
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await WebView.EnsureCoreWebView2Async();

        var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            VirtualHostName,
            wwwroot,
            Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);

        WebView.CoreWebView2.WebMessageReceived += async (_, args) =>
        {
            var rawJson = args.WebMessageAsJson;
            var response = await _router.DispatchAsync(NormalizeEnvelope(rawJson));
            var responseJson = JsonSerializer.Serialize(response, JsonOptions);
            WebView.CoreWebView2.PostWebMessageAsJson(responseJson);
        };

        WebView.CoreWebView2.Navigate($"https://{VirtualHostName}/index.html");

        // Deliberately not awaited: the UI shows whatever is already in the local database
        // while the first sync runs behind it. Fire-and-forget is safe because the scheduler
        // turns any failure into an event rather than an unhandled exception.
        _ = _sync.RunAutomaticAsync(_api.SyncProgressReporter(), _shutdown.Token);
    }

    /// <summary>
    /// Pushes an unsolicited message to the page. The bridge's request/response envelopes
    /// carry an <c>id</c>; these carry an <c>event</c> instead, so the page can tell them
    /// apart from a reply it is waiting on.
    ///
    /// <see cref="Progress{T}"/> raises its callback on the captured (UI) context, so this is
    /// already on the dispatcher thread when a sync reports from a worker.
    /// </summary>
    private void PushEvent(string name, object payload)
    {
        // A sync started by the timer resumes on a thread-pool thread, and PostWebMessageAsJson
        // is UI-thread only. Marshalling here rather than in the scheduler keeps the scheduler
        // free of any UI framework.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => PushEvent(name, payload));
            return;
        }

        if (WebView.CoreWebView2 is null) return;
        WebView.CoreWebView2.PostWebMessageAsJson(
            JsonSerializer.Serialize(new { @event = name, payload }, JsonOptions));
    }

    private static string NormalizeEnvelope(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        return doc.RootElement.ValueKind == JsonValueKind.String
            ? doc.RootElement.GetString()!
            : rawJson;
    }
}
