using System.IO;
using System.Reflection;
using System.Text.Json;
using GMHub.Data.Repositories;
using GMHub.Sync;
using Microsoft.Data.Sqlite;

namespace GMHub.App;

public static class AppConfig
{
    private static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GMHub");

    public static string DbPath => Path.Combine(AppDataDir, "gmhub.db");
    public static string ConnectionString => $"Data Source={DbPath}";

    public const string SeedDbFileName = "seed.db";

    /// <summary>
    /// A seed database shipped next to the executable becomes this user's starting database,
    /// so a first launch opens on real data instead of a blank app and a two-minute sync. It
    /// is only ever used when there's no database yet — an existing one is never overwritten,
    /// because it holds shortlists and planned lineups that exist nowhere else.
    ///
    /// Migrations still run afterwards, so a seed built by an older version is brought up to
    /// date rather than rejected.
    /// </summary>
    public static void AdoptSeedDbIfNoDatabaseYet()
    {
        if (File.Exists(DbPath)) return;
        var seed = Path.Combine(AppContext.BaseDirectory, SeedDbFileName);
        if (!File.Exists(seed)) return;
        try { File.Copy(seed, DbPath); }
        catch (IOException) { /* fall through to an empty database and a first sync */ }
        catch (UnauthorizedAccessException) { /* ditto */ }
    }

    public const string ServiceAccountFileName = "service-account.json";
    public static string ServiceAccountKeyPath => Path.Combine(AppDataDir, ServiceAccountFileName);
    public static bool HasServiceAccountKey => File.Exists(ServiceAccountKeyPath);

    /// <summary>
    /// A key file sitting next to the executable is adopted into the app's data directory on
    /// first run. That's what lets the app be handed over as "exe + key in one folder" without
    /// asking anyone to find AppData — and once adopted, the folder can be moved or deleted.
    /// </summary>
    public static void AdoptKeyBesideExecutable()
    {
        if (HasServiceAccountKey) return;
        var beside = Path.Combine(AppContext.BaseDirectory, ServiceAccountFileName);
        if (!File.Exists(beside)) return;
        try { File.Copy(beside, ServiceAccountKeyPath); }
        catch (IOException) { /* left for the Settings picker to sort out */ }
        catch (UnauthorizedAccessException) { /* ditto */ }
    }

    /// <summary>
    /// Which Google service account the stored key belongs to, so Settings can show what the
    /// app is connecting as. Null when there's no key or it isn't a service-account key.
    /// </summary>
    public static string? ServiceAccountEmail()
    {
        if (!HasServiceAccountKey) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(ServiceAccountKeyPath));
            return doc.RootElement.TryGetProperty("client_email", out var e) ? e.GetString() : null;
        }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// Rejects anything that isn't a Google service-account key, so a wrong file picked in
    /// Settings fails immediately with a clear reason rather than at the next sync.
    /// </summary>
    public static bool LooksLikeServiceAccountKey(string path, out string problem)
    {
        problem = "";
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.TryGetProperty("installed", out _) || root.TryGetProperty("web", out _))
            {
                problem = "That's an OAuth client file, not a service-account key. Service-account keys have a \"client_email\" and expire never.";
                return false;
            }
            var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type != "service_account")
            {
                problem = "That JSON isn't a service-account key (its \"type\" should be \"service_account\").";
                return false;
            }
            if (!root.TryGetProperty("client_email", out _) || !root.TryGetProperty("private_key", out _))
            {
                problem = "That key is missing \"client_email\" or \"private_key\".";
                return false;
            }
            return true;
        }
        catch (JsonException)
        {
            problem = "That file isn't valid JSON.";
            return false;
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            return false;
        }
    }

    public const string CurrentSeason = "S27";

    /// <summary>Future picks are always traded for the season after this one — the trade text
    /// names it ("dyl's S28 2nd Round Elite").</summary>
    public static string NextSeason =>
        $"S{int.Parse(CurrentSeason.TrimStart('S')) + 1}";

    /// <summary>Players per team in this league.</summary>
    public const int RosterSlots = 4;

    /// <summary>Set during preseason while the Tier Maker is being rebuilt: keeper rounds
    /// then come from the Contracts sheet's Count/Keeper tab instead.</summary>
    public const string TierMakerOutdatedKey = "tiermaker_outdated";

    /// <summary>
    /// What a fresh install assumes before anyone touches the toggle. True while the league's
    /// Tier Maker is mid-rebuild — otherwise a new install's first sync would read the stale
    /// Tier Maker and show wrong keeper rounds. FLIP THIS TO FALSE once the Tier Maker is
    /// current again for the new season.
    /// </summary>
    public const bool TierMakerOutdatedDefault = true;

    /// <summary>Whether to sync on startup and on the timer. On unless someone turns it off —
    /// a GM who never finds the button should still see fresh data.</summary>
    public const string AutoSyncKey = "auto_sync";

    public static bool AutoSyncEnabled(SqliteConnection connection)
    {
        var stored = SettingsRepository.Get(connection, AutoSyncKey);
        return stored is null || string.Equals(stored, "true", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TierMakerOutdated(SqliteConnection connection)
    {
        var stored = SettingsRepository.Get(connection, TierMakerOutdatedKey);
        return stored is null
            ? TierMakerOutdatedDefault
            : string.Equals(stored, "true", StringComparison.OrdinalIgnoreCase);
    }

    // Sheet IDs are per-league configuration, editable in Settings. These defaults are
    // this league's current sheets; a GM elsewhere replaces them without touching code.
    public static readonly Dictionary<string, (string Label, string Default, string Hint)> SheetSettings = new()
    {
        ["sheet_contracts"] = ("Contracts", "15iErDBrEPsB9AqYroMHh7oDC9Uf5hg7_BcNT9BmHwgw",
            "Franchises, Teams and Contracts tabs — who's signed where, plus tier caps"),
        ["sheet_tiermaker"] = ("Tier Maker", "1Z9ylVk_GeobDzik7kqeW2t81Z0Hg7wZdp0OrAlLnt_s",
            "Keeper rounds, effective MMR and the teams-per-tier table"),
        ["sheet_rpv"] = ("SBV — single season sheet", "1WnB3poDjQloV8pcyDlwCQMTbqspgHOBxHxXbO0LOo0k",
            "Aggregate RPV tab — SBV and prior tier. Season is read from the sheet's title"),
        ["sheet_sbv_folder"] = ("SPV group (Drive folder)", "1LAMtIXBGxl5quNLRUi-JQSYK7N4TsTO6",
            "Folder holding one sheet per season — every season in it loads, and new ones are picked up automatically. Paste the folder ID from its Drive URL"),
        ["sheet_rpv_folder"] = ("RPV group (Drive folder)", "1JtD3IdI0jqbKRxXOB1XPsw_c_FPSehky",
            "Folder holding one RPV sheet per season. The only source for demos and the accolade counts (cycles, hat tricks, playmakers, saviors) — without it those columns stay blank"),
        ["sheet_draftplanner"] = ("Draft Planner (your own)", "1xAWBRrUFwZFfkg3mbGNKAbDxIvTB45kXAKp4Ifpkx5U",
            "Its \"Draft Board Data\" tab — the only place a pick number is tied to the player taken with it. Drives the round/pick shown on invitations"),
        ["sheet_draftboard"] = ("Draft Board", "1kJqeH1aDhLuMdFuXpwu6Fov8a1bP866om0AvwT4Kys0",
            "Picks tab — this season's draft pick inventory"),
        ["sheet_members"] = ("Member registry", "135E24RWpTJqBdFqwoD4dOU0O_hb0KALtsv_gBVBYNlo",
            "Members tab — RSC ID to Discord ID, so trade messages ping the players involved"),
        ["sheet_futures"] = ("Futures log (next season)", "1XWIKNL1HjZspeU5wWGiqHMKJoMlB0Rg4rqc5xla1jQY",
            "The log of next season's future-pick trades. Not the Draft Board's own Futures tab — that one is last season's futures as they resolved into this draft")
    };

    /// <summary>
    /// Where releases are published. The update check reads this repo's latest release tag and
    /// compares it with the running build's version.
    /// </summary>
    public const string UpdateRepo = "AndrewEPrince/management-hub";

    /// <summary>The running build's version, from the assembly — never a hand-typed copy.</summary>
    public static string CurrentVersion =>
        System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0]
        ?? System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
        ?? "0.0.0";

    public const string InviteLinkKey = "invite_discord_link";
    public const string InviteGmKey = "invite_gm";
    public const string InvitePrefixKey = "invite_prefix";
    public const string InviteTemplateKey = "invite_template";

    /// <summary>
    /// The league's own draft-day welcome, copied from the Draft Planner's Server Invitations
    /// tab so the app starts with a message that already reads correctly. Entirely editable —
    /// the assistant GMs named here are this franchise's, not something the app knows.
    /// </summary>
    public const string DefaultInviteTemplate =
        "Congratulations, {player}! We've drafted you to {franchise}'s {tier} team, {team}!\n"
        + "\n"
        + "Welcome to {franchise}! Our GM is {gm}, and the Assistant GMs are Irozuh and Andrew. "
        + "Please reach out with any questions.\n"
        + "\n"
        + "Join our Discord server and if you're reading this during the draft, join us in the "
        + "Hang Out voice chat and introduce yourself!\n"
        + "{discord invite}\n"
        + "\n"
        + "We will hold a welcome meeting on Wednesday at 8:30 pm Eastern, before scrims. "
        + "Please try and make it, or let one of us know if you have to miss it.";

    public static SyncOptions BuildSyncOptions()
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        string Get(string key) => SettingsRepository.Get(connection, key) ?? SheetSettings[key].Default;

        return new SyncOptions(
            ContractsSpreadsheetId: Get("sheet_contracts"),
            TierMakerSpreadsheetId: Get("sheet_tiermaker"),
            RpvSpreadsheetId: Get("sheet_rpv"),
            DraftBoardSpreadsheetId: Get("sheet_draftboard"),
            Season: CurrentSeason)
        {
            SbvFolderId = Get("sheet_sbv_folder"),
            RpvFolderId = Get("sheet_rpv_folder"),
            FuturesSpreadsheetId = Get("sheet_futures"),
            MembersSpreadsheetId = Get("sheet_members"),
            TierMakerOutdated = TierMakerOutdated(connection)
        };
    }

    public static void EnsureAppDataDirExists() => Directory.CreateDirectory(AppDataDir);
}
