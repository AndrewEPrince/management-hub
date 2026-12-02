using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Dapper;
using GMHub.App.Bridge;
using GMHub.Core.Domain;
using GMHub.Data;
using GMHub.Data.Repositories;
using GMHub.Sync;
using GMHub.Sync.Auth;
using GMHub.Sync.Mappers;
using Microsoft.Data.Sqlite;

namespace GMHub.App;

public partial class MainWindow : Window
{
    private const string VirtualHostName = "gmhub.app";
    private readonly WebMessageRouter _router = new();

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

        _sync = new SyncScheduler(RunSyncAsync, automaticEnabled: AutomaticSyncEnabled);
        _sync.Started += t => PushEvent("sync.started", new { trigger = t.ToString().ToLowerInvariant() });
        _sync.Finished += (t, o) => PushEvent("sync.finished", Describe(t, o));
        _sync.Failed += (t, ex) => PushEvent("sync.finished", new
        {
            trigger = t.ToString().ToLowerInvariant(),
            ran = false,
            error = ex.Message
        });

        RegisterBridgeHandlers();
        Loaded += MainWindow_Loaded;
        Closed += (_, _) => _shutdown.Cancel();
    }

    /// <summary>Whether the background loop should sync on this tick. Read fresh each time so
    /// the Settings toggle takes effect without restarting the loop.</summary>
    private static bool AutomaticSyncEnabled()
    {
        if (!AppConfig.HasServiceAccountKey) return false;
        using var connection = new SqliteConnection(AppConfig.ConnectionString);
        connection.Open();
        return AppConfig.AutoSyncEnabled(connection);
    }

    /// <summary>
    /// Everything the invites screen renders. One shape whether it came from a load, a save or
    /// a poll, so the page never has to merge two different partial views of the same thing.
    /// </summary>
    /// <summary>
    /// Reads the franchise's own draft board and records which players IT drafted, with the
    /// pick they were taken at. Matched on TEAM name rather than GM: a pick can be traded, so
    /// the owner who used it is not always this franchise's GM, but the team receiving the
    /// player always is one of ours.
    /// </summary>
    /// <returns>How many picks were recognised, and why if none were.</returns>
    private static async Task<(int Found, string? Problem)> ReadDraftBoardAsync(
        SqliteConnection connection, GoogleSheetsClient client, string franchise)
    {
        var sheetId = SettingsRepository.Get(connection, "sheet_draftplanner")
            ?? AppConfig.SheetSettings["sheet_draftplanner"].Default;
        if (string.IsNullOrWhiteSpace(sheetId)) return (0, "No Draft Planner sheet configured.");

        IReadOnlyList<IReadOnlyList<string>> grid;
        try { grid = await client.GetValuesAsync(sheetId, "Draft Board Data"); }
        catch (Exception ex)
        {
            // Reported rather than swallowed: a silent zero here is indistinguishable from
            // "the draft hasn't started", and the usual cause is a sheet not shared with the
            // service account — which nobody can guess from an empty list.
            return (0, $"Could not read the Draft Planner: {ex.Message}");
        }

        var (drafted, warnings) = DraftBoardMapper.Parse(grid);
        if (drafted.Count == 0)
            return (0, warnings.FirstOrDefault() ?? "The draft board has no rows yet.");

        var myTeams = connection.Query<string>(
            """
            SELECT tm.name FROM teams tm
            JOIN franchises f ON f.franchise_id = tm.franchise_id
            WHERE f.franchise_name = @franchise;
            """, new { franchise }).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var mine = drafted.Where(d => d.Team is not null && myTeams.Contains(d.Team)).ToList();
        if (mine.Count == 0)
            return (0, $"Read {drafted.Count} drafted players, but none were taken by your teams "
                + $"({string.Join(", ", myTeams.Take(4))}…). Is this the right Draft Planner?");

        var now = DateTime.UtcNow.ToString("O");
        using var tx = connection.BeginTransaction();
        foreach (var d in mine)
        {
            DraftInviteRepository.RecordPick(
                connection, tx, franchise, d.RscId, d.PlayerName,
                d.Tier?.ToString() ?? (string.IsNullOrWhiteSpace(d.TierText) ? null : d.TierText),
                d.Team, d.DiscordId, d.Round, d.Pick, now);
        }
        tx.Commit();
        return (mine.Count, null);
    }

    private static bool ShowAll(JsonElement args)
        => args.ValueKind == JsonValueKind.Object
           && args.TryGetProperty("showAll", out var v) && v.ValueKind == JsonValueKind.True;

    private static string OwnFranchise(SqliteConnection connection)
        => SettingsRepository.Get(connection, "own_franchise_name")
           ?? throw new InvalidOperationException("No franchise selected in Settings.");

    private const string DiscordUserIdKey = "discord_user_id";
    private const string DiscordUserNameKey = "discord_user_name";

    /// <summary>
    /// The key this copy of the app files ratings under: the logged-in Discord user's id, which
    /// stays the same when they change their name, or "You" while nobody is logged in.
    /// </summary>
    private static string ScoutName(SqliteConnection connection)
        => SettingsRepository.Get(connection, DiscordUserIdKey) is { Length: > 0 } id
            ? id : LonglistRepository.LocalScout;

    private static object AuthState(SqliteConnection connection) => new
    {
        loggedIn = SettingsRepository.Get(connection, DiscordUserIdKey) is { Length: > 0 },
        name = SettingsRepository.Get(connection, DiscordUserNameKey)
    };

    private static object LonglistState(SqliteConnection connection)
    {
        var franchise = SettingsRepository.Get(connection, "own_franchise_name");
        if (franchise is null) return new { franchiseName = (string?)null, entries = Array.Empty<object>() };

        var me = ScoutName(connection);
        var list = LonglistRepository.List(connection, franchise);
        return new
        {
            franchiseName = franchise,
            scout = me,
            categories = LonglistRepository.Categories.Select(c => c.Key),
            entries = list.Select(e =>
            {
                var mine = e.Sheets.FirstOrDefault(s => s.Scout == me);
                return new
                {
                    entryId = e.EntryId,
                    rscId = e.RscId,
                    playerName = e.PlayerName,
                    designation = e.Designation,
                    priority = e.Priority != 0,
                    targetRound = e.TargetRound,
                    mmr = e.Mmr,
                    tier = e.Tier,
                    tierRank = e.TierRank,
                    keeperRound = e.KeeperRound,
                    contractStatus = e.ContractStatus,
                    onShortlist = e.OnShortlist != 0,
                    scores = e.Scores,
                    overall = e.Overall,
                    adjustedScores = e.AdjustedScores,
                    adjustedOverall = e.AdjustedOverall,
                    scoutCount = e.ScoutCount,
                    // Only this scout's own sheet goes to the scouting screen. Nobody is shown
                    // another scout's numbers while they rate, so they cannot anchor on them.
                    myRatings = mine?.Ratings ?? new long?[LonglistRepository.Categories.Length],
                    myNote = mine?.Note,
                    notes = e.Sheets.Where(s => !string.IsNullOrWhiteSpace(s.Note))
                        .Select(s => new { scout = s.ScoutName, note = s.Note })
                };
            })
        };
    }

    /// <param name="showAll">
    /// Include the baseline roster, not just players drafted since tracking began. Needed when
    /// the app is set up AFTER a draft has already run: everyone is then baseline, the picks
    /// list is empty, and there would otherwise be no way to reach the people who need a
    /// welcome message.
    /// </param>
    private static object InvitesState(SqliteConnection? existing = null, bool showAll = false)
    {
        var connection = existing;
        SqliteConnection? owned = null;
        if (connection is null)
        {
            owned = new SqliteConnection(AppConfig.ConnectionString);
            owned.Open();
            connection = owned;
        }

        try
        {
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            if (string.IsNullOrWhiteSpace(own)) return new { franchiseName = (string?)null };

            // Defaults come from the league's own Franchises tab, so the GM and prefix are
            // right without being typed — but stay overridable, because the sheet spells a GM
            // by their league handle and a welcome message may want something friendlier.
            var f = connection.QuerySingleOrDefault(
                "SELECT gm_display_name AS Gm, prefix AS Prefix FROM franchises WHERE franchise_name = @own;",
                new { own });

            DraftInviteRepository.Reconcile(connection, own!, DateTime.UtcNow.ToString("O"));

            // Every free agent becomes draft-eligible before the draft, so the DE count IS the
            // pool still to be picked — a straight read of how far the draft has left to run.
            var poolLeft = connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM player_pool WHERE contract_status = 'Draft Eligible';");

            return new
            {
                franchiseName = own,
                gm = SettingsRepository.Get(connection, AppConfig.InviteGmKey) ?? (string?)f?.Gm,
                prefix = SettingsRepository.Get(connection, AppConfig.InvitePrefixKey) ?? (string?)f?.Prefix,
                discordInvite = SettingsRepository.Get(connection, AppConfig.InviteLinkKey) ?? "",
                template = SettingsRepository.Get(connection, AppConfig.InviteTemplateKey) ?? AppConfig.DefaultInviteTemplate,
                tags = InviteTemplate.Tags.Select(t => new { tag = t.Tag, describes = t.Describes }),
                unknownTags = InviteTemplate.UnknownTags(
                    SettingsRepository.Get(connection, AppConfig.InviteTemplateKey) ?? AppConfig.DefaultInviteTemplate),
                poolLeft,
                showAll,
                baselineCount = DraftInviteRepository.List(connection, own!, picksOnly: false)
                    .Count(p => p.IsPick == 0),
                picks = DraftInviteRepository.List(connection, own!, picksOnly: !showAll)
            };
        }
        finally { owned?.Dispose(); }
    }

    /// <summary>The actual sync. Shared by the button and the timer so they can't diverge.</summary>
    private async Task<SyncRunResult> RunSyncAsync(IProgress<SyncProgress>? progress, CancellationToken ct)
    {
        if (!AppConfig.HasServiceAccountKey)
            throw new InvalidOperationException(
                "No Google key yet. Put the league's service-account.json in the same folder as GMHub.App.exe and restart, "
                + "or use \"Choose key file\" under Google access above.");

        var service = ServiceAccountCredentialProvider.CreateSheetsService(AppConfig.ServiceAccountKeyPath);
        var drive = ServiceAccountCredentialProvider.CreateDriveService(AppConfig.ServiceAccountKeyPath);
        var client = new GoogleSheetsClient(service);
        var folders = new GoogleDriveFolderClient(drive);
        var orchestrator = new SyncOrchestrator(
            client, AppConfig.ConnectionString, AppConfig.BuildSyncOptions(), folders);

        var result = await orchestrator.RunAsync(progress, ct);
        SettingsRepository.SetNow(AppConfig.ConnectionString, "last_sync_utc");
        return result;
    }

    /// <summary><see cref="Progress{T}"/> marshals to the UI thread, so the push is safe from
    /// a sync running on the timer as well as one started from the page.</summary>
    private IProgress<SyncProgress> SyncProgressReporter() => new Progress<SyncProgress>(p =>
        PushEvent("sync.progress", new
        {
            step = p.Step,
            totalSteps = p.TotalSteps,
            label = p.Label,
            fraction = p.Fraction
        }));

    private static object Describe(SyncTrigger trigger, SyncOutcome outcome) => new
    {
        trigger = trigger.ToString().ToLowerInvariant(),
        ran = outcome.Ran,
        skippedBecause = outcome.SkippedBecause,
        tabsSynced = outcome.Result?.TabsSynced ?? [],
        warnings = outcome.Result?.Warnings ?? [],
        errors = outcome.Result?.Errors ?? [],
        sbvSeason = outcome.Result?.SbvSeason,
        sbvNote = outcome.Result?.SbvNote,
        futuresNote = outcome.Result?.FuturesNote
    };

    private void RegisterBridgeHandlers()
    {
        _router.On("ping", _ => Task.FromResult<object?>(new
        {
            reply = "pong",
            servedAtUtc = DateTime.UtcNow.ToString("O"),
            // Carried on the call the page already makes at startup, so the version appears
            // without a second round-trip.
            version = AppConfig.CurrentVersion
        }));

        // Goes through the same scheduler as the timer, so pressing the button during a
        // background sync is declined rather than starting a second one.
        _router.On("sync.run", async _ =>
        {
            var outcome = await _sync.RunOnceAsync(SyncTrigger.Manual, SyncProgressReporter(), _shutdown.Token);
            if (!outcome.Ran && outcome.Result is null && outcome.SkippedBecause is { } why
                && why != "a sync is already running" && why != "cancelled")
                throw new InvalidOperationException(why);

            return Describe(SyncTrigger.Manual, outcome);
        });

        _router.On("sync.state", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            return Task.FromResult<object?>(new
            {
                running = _sync.IsRunning,
                automatic = AppConfig.AutoSyncEnabled(connection),
                intervalMinutes = (int)SyncScheduler.DefaultInterval.TotalMinutes,
                lastSyncUtc = SettingsRepository.Get(connection, "last_sync_utc")
            });
        });

        _router.On("sync.setAutomatic", args =>
        {
            var on = args.GetProperty("value").GetBoolean();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            SettingsRepository.Set(connection, AppConfig.AutoSyncKey, on ? "true" : "false");
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("shortlist.get", args =>
        {
            var tierId = args.GetProperty("tierId").GetInt32();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");
            var sbvSeason = SettingsRepository.Get(connection, "sbv_season");

            var tier = connection.QuerySingle(
                "SELECT ti.name AS Name, td.cap AS Cap FROM tiers ti LEFT JOIN tier_defs td ON td.tier_id = ti.tier_id WHERE ti.tier_id = @tierId;",
                new { tierId });

            var entries = ShortlistRepository.List(connection, franchise, tierId, sbvSeason);

            // What the longlist holds on each shortlisted player — the round, the scores and
            // the scouts' notes — so the judgement made there is in front of you where the
            // ranking happens. Matched the way the two lists both identify a player: by RSC
            // ID, or by name for someone typed in by hand. Keyed by shortlist entry id.
            var longlist = LonglistRepository.List(connection, franchise)
                .ToDictionary(l => l.RscId ?? l.PlayerName);
            var scouting = entries
                .Where(e => longlist.ContainsKey(e.RscId ?? e.PlayerName))
                .ToDictionary(e => e.EntryId.ToString(), e =>
                {
                    var l = longlist[e.RscId ?? e.PlayerName];
                    return (object)new
                    {
                        targetRound = l.TargetRound,
                        designation = l.Designation,
                        priority = l.Priority != 0,
                        // The adjusted figures: the same ones the longlist shows by default.
                        scores = l.AdjustedScores,
                        overall = l.AdjustedOverall,
                        scoutCount = l.ScoutCount,
                        notes = l.Sheets.Where(s => !string.IsNullOrWhiteSpace(s.Note))
                            .Select(s => new { scout = s.ScoutName, note = s.Note })
                    };
                });

            return Task.FromResult<object?>(new
            {
                franchiseName = franchise,
                tierId,
                tierName = (string)tier.Name,
                scouting,
                cap = (double?)tier.Cap,
                sbvSeason,
                sbvSeasonsLoaded = SettingsRepository.Get(connection, "sbv_seasons_loaded"),
                plan = TeamPlanRepository.Get(connection, franchise, tierId),
                // How MANY picks this franchise holds per round in this tier. The count
                // matters, not just presence: two round-1 keepers cannot both be retained
                // on a single round-1 pick.
                ownedRoundCounts = DraftPickRepository.OwnedInTier(connection, franchise, tierId, AppConfig.SeasonOn(connection))
                    .GroupBy(p => p.Round)
                    .OrderBy(g => g.Key)
                    .ToDictionary(g => g.Key.ToString(), g => g.Count()),
                entries
            });
        });

        _router.On("plan.set", args =>
        {
            var tierId = args.GetProperty("tierId").GetInt32();
            var notes = args.TryGetProperty("notes", out var n) ? n.GetString() : null;
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");
            TeamPlanRepository.Set(connection, franchise, tierId, notes);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("shortlist.search", args =>
        {
            var query = args.GetProperty("query").GetString() ?? string.Empty;
            var tierId = args.GetProperty("tierId").GetInt32();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            if (query.Trim().Length < 2) return Task.FromResult<object?>(new { results = Array.Empty<object>() });

            var franchise = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");
            var sbvSeason = SettingsRepository.Get(connection, "sbv_season");
            return Task.FromResult<object?>(new
            {
                results = ShortlistRepository.SearchPool(connection, franchise, tierId, query.Trim(), sbvSeason)
            });
        });

        _router.On("shortlist.add", args =>
        {
            var tierId = args.GetProperty("tierId").GetInt32();
            var playerName = args.GetProperty("playerName").GetString() ?? throw new ArgumentException("playerName required");
            var rscId = args.TryGetProperty("rscId", out var r) ? r.GetString() : null;

            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");
            // Unplaced: everything added lands in the triage queue so you can tell what you
            // have actually ranked from what merely got appended.
            var added = ShortlistRepository.Add(connection, franchise, tierId, rscId, playerName, placed: false);
            return Task.FromResult<object?>(new { ok = true, added, playerName });
        });

        _router.On("shortlist.place", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            ShortlistRepository.Place(
                connection, args.GetProperty("entryId").GetInt64(), args.GetProperty("rank").GetInt32());
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("shortlist.unplace", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            ShortlistRepository.Unplace(connection, args.GetProperty("entryId").GetInt64());
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("shortlist.remove", args =>
        {
            var entryId = args.GetProperty("entryId").GetInt64();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            ShortlistRepository.Remove(connection, entryId);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("shortlist.reorder", args =>
        {
            var entryId = args.GetProperty("entryId").GetInt64();
            var newRank = args.GetProperty("newRank").GetInt32();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            ShortlistRepository.Reorder(connection, entryId, newRank);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("roster.place", args =>
        {
            var entryId = args.GetProperty("entryId").GetInt64();
            var slot = args.TryGetProperty("slot", out var s) && s.ValueKind != JsonValueKind.Null
                ? s.GetInt32() : (int?)null;
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var placed = ShortlistRepository.PlaceInRoster(connection, entryId, AppConfig.RosterSlots, slot);
            return Task.FromResult<object?>(new { ok = placed is not null, slot = placed });
        });

        _router.On("roster.unplace", args =>
        {
            var entryId = args.GetProperty("entryId").GetInt64();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            ShortlistRepository.RemoveFromRoster(connection, entryId);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("shortlist.setNotes", args =>
        {
            var entryId = args.GetProperty("entryId").GetInt64();
            var notes = args.TryGetProperty("notes", out var n) ? n.GetString() : null;
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            ShortlistRepository.SetNotes(connection, entryId, notes);
            return Task.FromResult<object?>(new { ok = true });
        });

        // Remembering the open team means the planner reopens where you left off rather
        // than resetting to the top tier every launch.
        _router.On("ui.getSelectedTier", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var raw = SettingsRepository.Get(connection, "selected_tier_id");
            return Task.FromResult<object?>(new { tierId = int.TryParse(raw, out var t) ? t : (int?)null });
        });

        _router.On("ui.setSelectedTier", args =>
        {
            var tierId = args.GetProperty("tierId").GetInt32();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            SettingsRepository.Set(connection, "selected_tier_id", tierId.ToString());
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("trade.franchises", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            var names = connection.Query<string>(
                """
                SELECT DISTINCT f.franchise_name FROM franchises f
                JOIN draft_picks dp ON dp.owning_franchise_id = f.franchise_id
                ORDER BY f.franchise_name;
                """).ToList();
            return Task.FromResult<object?>(new { own, names });
        });

        _router.On("trade.sides", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();

            var mine = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");
            var theirs = args.TryGetProperty("partner", out var t) ? t.GetString() : null;

            // Remember the trade partner so the tab reopens on the same matchup.
            if (!string.IsNullOrWhiteSpace(theirs))
                SettingsRepository.Set(connection, "trade_partner", theirs!);
            else
                theirs = SettingsRepository.Get(connection, "trade_partner");

            if (string.IsNullOrWhiteSpace(theirs) || theirs == mine)
            {
                theirs = connection.QuerySingleOrDefault<string?>(
                    """
                    SELECT f.franchise_name FROM franchises f
                    JOIN draft_picks dp ON dp.owning_franchise_id = f.franchise_id
                    WHERE f.franchise_name <> @mine
                    GROUP BY f.franchise_name ORDER BY f.franchise_name LIMIT 1;
                    """, new { mine });
            }
            if (string.IsNullOrWhiteSpace(theirs))
                return Task.FromResult<object?>(new { empty = true });

            var tiers = connection.Query(
                "SELECT tier_id AS TierId, name AS Name, rank_order AS RankOrder FROM tiers ORDER BY rank_order;")
                .Select(r => new { tierId = (long)r.TierId, name = (string)r.Name })
                .ToList();

            return Task.FromResult<object?>(new
            {
                sides = TradeInventoryRepository.ForTrade(connection, mine, theirs!, AppConfig.SeasonOn(connection)),
                tiers,
                nextSeason = SeasonNumber.Next(AppConfig.SeasonOn(connection))
            });
        });

        _router.On("players.list", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            // The whole pool comes over once and is filtered in the page, so the chips react
            // instantly instead of round-tripping per keystroke.
            return Task.FromResult<object?>(new
            {
                ownFranchise = own,
                players = PlayerProfileRepository.List(connection, own, search: null, limit: 5000)
            });
        });

        // The tier hub, laid out like the league's own PremHub / EliteHub tabs.
        _router.On("players.table", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            return Task.FromResult<object?>(new
            {
                ownFranchise = own,
                rows = PlayerProfileRepository.TierHub(connection, own)
            });
        });

        _router.On("players.profile", args =>
        {
            var rscId = args.GetProperty("rscId").GetString() ?? "";
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var profile = PlayerProfileRepository.Load(connection, rscId);
            return Task.FromResult<object?>(profile is null ? new { found = false } : new
            {
                found = true,
                profile
            });
        });

        // The scouting card behind a player's name in the Roster Planner. It composes rather
        // than duplicates: the playstyle radar and season history are the same ones the Players
        // tab builds, with the franchise's own tryout judgement layered on top.
        _router.On("scouting.get", args =>
        {
            var rscId = args.GetProperty("rscId").GetString() ?? "";
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");

            var profile = PlayerProfileRepository.Load(connection, rscId);
            return Task.FromResult<object?>(new
            {
                found = profile is not null,
                profile,
                tryouts = string.IsNullOrWhiteSpace(own)
                    ? []
                    : TryoutRepository.ScoutingFor(connection, own!, rscId)
            });
        });

        _router.On("draft.board", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            if (string.IsNullOrWhiteSpace(own))
                return Task.FromResult<object?>(new { franchiseName = (string?)null });

            var tiers = connection.Query(
                """
                SELECT t.tier_id AS TierId, t.name AS Name FROM teams tm
                JOIN tiers t ON t.tier_id = tm.tier_id
                JOIN franchises f ON f.franchise_id = tm.franchise_id
                WHERE f.franchise_name = @own ORDER BY t.rank_order;
                """, new { own })
                .Select(r => new { tierId = (long)r.TierId, name = (string)r.Name }).ToList();

            var tierId = args.TryGetProperty("tierId", out var t) && t.ValueKind == JsonValueKind.Number
                ? t.GetInt64() : tiers.FirstOrDefault()?.tierId ?? 0;

            // State per player: ours, gone to someone else, or still on the board. Derived from
            // the pool's franchise column, which the draft poll keeps current to ten seconds.
            var rows = connection.Query(
                """
                SELECT se.entry_id AS EntryId, se.rank AS Rank, se.placed AS Placed,
                       se.player_name AS Name, se.rsc_id AS RscId, se.notes AS Notes,
                       pp.current_mmr AS Mmr, pp.keeper_round AS KeeperRound,
                       pp.contract_status AS Status, pp.franchise_name AS Franchise,
                       pp.team_name AS TeamName, t.name AS TierName,
                       pp.discord_id AS DiscordId,
                       di.round AS Round, di.pick AS Pick, di.invited AS Invited
                FROM shortlist_entries se
                LEFT JOIN player_pool pp ON pp.rsc_id = se.rsc_id
                LEFT JOIN tiers t ON t.tier_id = pp.tier_id
                LEFT JOIN draft_invites di ON di.rsc_id = se.rsc_id
                WHERE se.franchise_name = @own AND se.tier_id = @tierId
                ORDER BY se.placed DESC, se.rank;
                """, new { own, tierId })
                .Select(r =>
                {
                    var franchise = (string?)r.Franchise;
                    var mine = franchise is not null
                        && string.Equals(franchise, own, StringComparison.OrdinalIgnoreCase);
                    return new
                    {
                        entryId = (long)r.EntryId,
                        rank = (long)r.Rank,
                        placed = (long)r.Placed,
                        name = (string)r.Name,
                        rscId = (string?)r.RscId,
                        notes = (string?)r.Notes,
                        mmr = (double?)r.Mmr,
                        keeperRound = (long?)r.KeeperRound,
                        status = (string?)r.Status,
                        franchise,
                        teamName = (string?)r.TeamName,
                        tierName = (string?)r.TierName,
                        discordId = (string?)r.DiscordId,
                        round = (long?)r.Round,
                        pick = (long?)r.Pick,
                        invited = (long?)r.Invited == 1,
                        state = mine ? "ours" : franchise is not null ? "taken" : "open",
                    };
                }).ToList();

            // Players we took in this tier who were never on the shortlist. Without these the
            // board shows an incomplete picture of our own draft — a pick made off-list simply
            // would not appear anywhere.
            var shortlistIds = rows.Where(r => r.rscId is not null).Select(r => r.rscId!).ToList();
            var oursOffList = connection.Query(
                """
                SELECT pp.rsc_id AS RscId, pp.player_name AS Name, pp.current_mmr AS Mmr,
                       pp.keeper_round AS KeeperRound, pp.team_name AS TeamName,
                       t.name AS TierName, pp.discord_id AS DiscordId,
                       di.round AS Round, di.pick AS Pick, di.invited AS Invited
                FROM player_pool pp
                LEFT JOIN tiers t ON t.tier_id = pp.tier_id
                LEFT JOIN draft_invites di ON di.rsc_id = pp.rsc_id
                WHERE pp.franchise_name = @own AND pp.tier_id = @tierId
                  AND (@noneShort = 1 OR pp.rsc_id NOT IN @shortlistIds)
                ORDER BY (di.round IS NULL), di.round, di.pick, pp.current_mmr DESC;
                """, new { own, tierId, shortlistIds, noneShort = shortlistIds.Count == 0 ? 1 : 0 })
                .Select(r => new
                {
                    rscId = (string)r.RscId,
                    name = (string)r.Name,
                    mmr = (double?)r.Mmr,
                    keeperRound = (long?)r.KeeperRound,
                    teamName = (string?)r.TeamName,
                    tierName = (string?)r.TierName,
                    discordId = (string?)r.DiscordId,
                    round = (long?)r.Round,
                    pick = (long?)r.Pick,
                    invited = (long?)r.Invited == 1
                }).ToList();

            // Everyone else still takeable in this tier, best first — for when the shortlist
            // runs out mid-draft and the next pick has to come from somewhere.
            //
            // Draft Eligible and Free Agent only: every FA becomes draft-eligible before the
            // draft, so those two ARE the pool. "Perm FA in Waiting" is deliberately excluded —
            // they are not in the draft, and listing them would offer picks that cannot be made.
            var shortlisted = rows.Where(r => r.rscId is not null).Select(r => r.rscId!).ToList();
            var rest = connection.Query(
                """
                SELECT rsc_id AS RscId, player_name AS Name, current_mmr AS Mmr,
                       keeper_round AS KeeperRound, contract_status AS Status
                FROM player_pool
                WHERE tier_id = @tierId
                  AND COALESCE(franchise_name, '') = ''
                  AND contract_status IN ('Draft Eligible', 'Free Agent')
                  AND (@none = 1 OR rsc_id NOT IN @shortlisted)
                ORDER BY current_mmr DESC, player_name
                LIMIT 200;
                """, new { tierId, shortlisted, none = shortlisted.Count == 0 ? 1 : 0 })
                .Select(r => new
                {
                    rscId = (string)r.RscId,
                    name = (string)r.Name,
                    mmr = (double?)r.Mmr,
                    keeperRound = (long?)r.KeeperRound,
                    status = (string?)r.Status
                }).ToList();

            return Task.FromResult<object?>(new
            {
                franchiseName = own,
                tiers,
                tierId,
                rows,
                oursOffList,
                rest,
                // The board renders the welcome message itself so Invite can copy without a
                // round trip — the same settings the Invites screen uses, one definition.
                invite = new
                {
                    template = SettingsRepository.Get(connection, AppConfig.InviteTemplateKey)
                        ?? AppConfig.DefaultInviteTemplate,
                    franchise = own,
                    prefix = SettingsRepository.Get(connection, AppConfig.InvitePrefixKey)
                        ?? connection.ExecuteScalar<string?>(
                            "SELECT prefix FROM franchises WHERE franchise_name = @own;", new { own }),
                    gm = SettingsRepository.Get(connection, AppConfig.InviteGmKey)
                        ?? connection.ExecuteScalar<string?>(
                            "SELECT gm_display_name FROM franchises WHERE franchise_name = @own;", new { own }),
                    discordInvite = SettingsRepository.Get(connection, AppConfig.InviteLinkKey) ?? ""
                },
                poolLeft = connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM player_pool WHERE contract_status = 'Draft Eligible';")
            });
        });

        _router.On("updates.check", async _ =>
        {
            var result = await UpdateChecker.CheckAsync(AppConfig.UpdateRepo, AppConfig.CurrentVersion);
            return new
            {
                result.Available,
                result.Latest,
                result.Current,
                result.Url,
                result.Notes,
                result.Problem,
                result.DownloadUrl,
                result.AssetName,
                repo = AppConfig.UpdateRepo
            };
        });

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

        _router.On("invites.get", args => Task.FromResult<object?>(
            InvitesState(showAll: args.TryGetProperty("showAll", out var a) && a.ValueKind == JsonValueKind.True)));

        /// A DRAFT-ONLY read: one tab, not the whole sync. The page polls this every ten
        /// seconds while a draft is running, which a full sync could not sustain — but the
        /// Contracts tab alone is about 1,500 rows and cheap enough to ask for repeatedly.
        _router.On("invites.poll", async _ =>
        {
            if (!AppConfig.HasServiceAccountKey)
                return new { ok = false, reason = "no Google key" };

            var options = AppConfig.BuildSyncOptions();
            var client = new GoogleSheetsClient(
                ServiceAccountCredentialProvider.CreateSheetsService(AppConfig.ServiceAccountKeyPath));

            var grid = await client.GetValuesAsync(options.ContractsSpreadsheetId, options.ContractsRange);
            var (players, _) = ContractsMapper.Parse(grid);

            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            if (string.IsNullOrWhiteSpace(own)) return new { ok = false, reason = "no franchise set" };

            // EVERY franchise's signings, not just this one: the draft board has to grey out a
            // shortlisted player the moment someone else takes them, which is only knowable
            // from the other teams' rows. Updating in place rather than replacing the pool
            // keeps the columns this read does not carry — Discord IDs, keeper rounds, MMR —
            // which a wholesale replace would blank until the next full sync.
            using (var tx = connection.BeginTransaction())
            {
                connection.Execute(
                    """
                    UPDATE player_pool
                    SET franchise_name = @FranchiseName, team_name = @TeamName,
                        tier_id = COALESCE(@tierId, tier_id), contract_status = @ContractStatus
                    WHERE rsc_id = @RscId;
                    """,
                    players.Select(p => new
                    {
                        p.FranchiseName, p.TeamName, tierId = (int?)p.Tier, p.ContractStatus, p.RscId
                    }), tx);
                tx.Commit();
            }

            var fresh = DraftInviteRepository.Reconcile(connection, own!, DateTime.UtcNow.ToString("O"));
            var picked = await ReadDraftBoardAsync(connection, client, own!);

            return new { ok = true, fresh = fresh.Count, drafted = picked, state = InvitesState(connection, ShowAll(_)) };
        });

        // Reads the draft board on demand — one tab, no contracts read. Separate from the ten
        // second poll so opening the tab doesn't fire a network call every time.
        _router.On("invites.pullBoard", async args =>
        {
            if (!AppConfig.HasServiceAccountKey) return new { ok = false, reason = "no Google key" };

            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            if (string.IsNullOrWhiteSpace(own)) return new { ok = false, reason = "no franchise set" };

            var client = new GoogleSheetsClient(
                ServiceAccountCredentialProvider.CreateSheetsService(AppConfig.ServiceAccountKeyPath));
            var (found, problem) = await ReadDraftBoardAsync(connection, client, own!);

            return new { ok = true, found, reason = problem, state = InvitesState(connection, ShowAll(args)) };
        });

        _router.On("invites.save", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            void Put(string key, string prop)
            {
                if (args.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String)
                    SettingsRepository.Set(connection, key, v.GetString() ?? "");
            }
            Put(AppConfig.InviteLinkKey, "discordInvite");
            Put(AppConfig.InviteGmKey, "gm");
            Put(AppConfig.InvitePrefixKey, "prefix");
            Put(AppConfig.InviteTemplateKey, "template");
            return Task.FromResult<object?>(new { ok = true, state = InvitesState(connection, ShowAll(args)) });
        });

        _router.On("invites.setFlag", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var rscId = args.GetProperty("rscId").GetString() ?? "";
            var value = args.GetProperty("value").GetBoolean();
            if (args.GetProperty("flag").GetString() == "joined")
                DraftInviteRepository.SetJoined(connection, rscId, value);
            else
                DraftInviteRepository.SetInvited(connection, rscId, value);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("invites.reset", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            if (!string.IsNullOrWhiteSpace(own))
            {
                DraftInviteRepository.Reset(connection, own!);
                DraftInviteRepository.Reconcile(connection, own!, DateTime.UtcNow.ToString("O"));
            }
            return Task.FromResult<object?>(new { ok = true, state = InvitesState(connection, ShowAll(args)) });
        });

        // ---- who is using the app ----

        _router.On("auth.get", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            return Task.FromResult<object?>(AuthState(connection));
        });

        _router.On("auth.login", async _ =>
        {
            // No connection is held open while the browser is: this can take minutes.
            var user = await DiscordLogin.LoginAsync(DiscordLogin.ClientId, CancellationToken.None);

            using var db = new SqliteConnection(AppConfig.ConnectionString);
            db.Open();
            // Only the id and name are kept. That is the whole of "staying logged in": the app
            // remembers who it was told you are until you log out.
            SettingsRepository.Set(db, DiscordUserIdKey, user.Id);
            SettingsRepository.Set(db, DiscordUserNameKey, user.Name);
            LonglistRepository.NameScout(db, user.Id, user.Name);
            LonglistRepository.ClaimLocalRatings(db, user.Id);
            return AuthState(db);
        });

        _router.On("auth.logout", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            // Ratings already made stay filed under that person; logging out only stops new
            // ones being attributed to them.
            SettingsRepository.Set(connection, DiscordUserIdKey, "");
            SettingsRepository.Set(connection, DiscordUserNameKey, "");
            return Task.FromResult<object?>(AuthState(connection));
        });

        // ---- longlist ----
        //
        // Every change answers with the whole list again. It is small, and the scores on a
        // card are worked out from every scout's ratings, so handing back the fresh list is
        // simpler and safer than having the page redo that arithmetic and drift from it.

        _router.On("longlist.get", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            return Task.FromResult<object?>(LonglistState(connection));
        });

        _router.On("longlist.add", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var name = (args.GetProperty("playerName").GetString() ?? "").Trim();
            if (name.Length == 0) return Task.FromResult<object?>(new { added = false });

            string? rscId;
            if (args.TryGetProperty("rscId", out var r) && r.ValueKind == JsonValueKind.String)
            {
                rscId = r.GetString();
            }
            else
            {
                // A typed name links to the pool only when exactly one player has it — the
                // same rule the tryouts use, for the same reason.
                var matches = connection.Query<string>(
                    "SELECT rsc_id FROM player_pool WHERE player_name = @name COLLATE NOCASE LIMIT 2;",
                    new { name }).ToList();
                rscId = matches.Count == 1 ? matches[0] : null;
            }

            var added = LonglistRepository.Add(connection, OwnFranchise(connection), rscId, name);
            return Task.FromResult<object?>(new { added, state = LonglistState(connection) });
        });

        _router.On("longlist.remove", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            LonglistRepository.Remove(connection, args.GetProperty("entryId").GetInt64());
            return Task.FromResult<object?>(new { state = LonglistState(connection) });
        });

        _router.On("longlist.setDesignation", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            LonglistRepository.SetDesignation(
                connection, args.GetProperty("entryId").GetInt64(),
                args.TryGetProperty("designation", out var d) && d.ValueKind == JsonValueKind.String
                    ? d.GetString() : null);
            return Task.FromResult<object?>(new { state = LonglistState(connection) });
        });

        // A player's record, for the right-hand side of the scouting view.
        _router.On("longlist.history", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var rscId = args.GetProperty("rscId").GetString() ?? "";
            var seasons = PlayerHistoryRepository.Seasons(connection, rscId);
            return Task.FromResult<object?>(new
            {
                seasons,
                average = PlayerHistoryRepository.Average(seasons)
            });
        });

        _router.On("longlist.setPriority", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            LonglistRepository.SetPriority(
                connection, args.GetProperty("entryId").GetInt64(),
                args.GetProperty("priority").GetBoolean());
            return Task.FromResult<object?>(new { state = LonglistState(connection) });
        });

        _router.On("longlist.setRound", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            LonglistRepository.SetTargetRound(
                connection, args.GetProperty("entryId").GetInt64(),
                args.TryGetProperty("round", out var r) && r.ValueKind == JsonValueKind.Number
                    ? r.GetInt64() : null);
            return Task.FromResult<object?>(new { state = LonglistState(connection) });
        });

        _router.On("longlist.setRating", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            LonglistRepository.SetRating(
                connection, args.GetProperty("entryId").GetInt64(), ScoutName(connection),
                args.GetProperty("category").GetString() ?? "",
                args.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number
                    ? v.GetInt64() : null);
            return Task.FromResult<object?>(new { state = LonglistState(connection) });
        });

        _router.On("longlist.setNote", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            LonglistRepository.SetNote(
                connection, args.GetProperty("entryId").GetInt64(), ScoutName(connection),
                args.TryGetProperty("note", out var n) ? n.GetString() : null);
            return Task.FromResult<object?>(new { state = LonglistState(connection) });
        });

        _router.On("longlist.toShortlist", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = OwnFranchise(connection);
            var entryId = args.GetProperty("entryId").GetInt64();
            var entry = LonglistRepository.List(connection, franchise).FirstOrDefault(e => e.EntryId == entryId);
            if (entry is null) return Task.FromResult<object?>(new { ok = false, reason = "not on the longlist" });

            // A shortlist belongs to one tier's team, and the pool is the only thing that says
            // which tier a player is in. Someone typed in by hand has none, and guessing would
            // file them under a team they cannot play for.
            if (entry.TierId is null)
                return Task.FromResult<object?>(new { ok = false, reason = "not in the player pool, so there is no tier to file them under" });

            var added = ShortlistRepository.Add(
                connection, franchise, (int)entry.TierId.Value, entry.RscId, entry.PlayerName, placed: false);
            return Task.FromResult<object?>(new
            {
                ok = true, added, tier = entry.Tier, name = entry.PlayerName, state = LonglistState(connection)
            });
        });

        _router.On("tryout.get", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");
            if (string.IsNullOrWhiteSpace(own))
                return Task.FromResult<object?>(new { franchiseName = (string?)null });

            var sessions = TryoutRepository.Sessions(connection, own);
            long? id = args.TryGetProperty("sessionId", out var s) && s.ValueKind == JsonValueKind.Number
                ? s.GetInt64() : sessions.FirstOrDefault()?.SessionId;

            if (id is null || sessions.All(x => x.SessionId != id))
                id = sessions.FirstOrDefault()?.SessionId;

            var tiers = connection.Query(
                """
                SELECT t.tier_id AS TierId, t.name AS Name FROM teams tm
                JOIN tiers t ON t.tier_id = tm.tier_id
                JOIN franchises f ON f.franchise_id = tm.franchise_id
                WHERE f.franchise_name = @own ORDER BY t.rank_order;
                """, new { own })
                .Select(r => new { tierId = (long)r.TierId, name = (string)r.Name }).ToList();

            return Task.FromResult<object?>(new
            {
                franchiseName = own,
                tiers,
                sessions,
                sessionId = id,
                minPlayers = TryoutRotations.MinPlayers,
                perLobby = TryoutRotations.PerLobby,
                participants = id is null ? [] : TryoutRepository.Participants(connection, id.Value),
                rotations = id is null ? [] : TryoutRepository.Rotations(connection, id.Value),
                bench = id is null
                    ? new Dictionary<int, IReadOnlyList<int>>()
                    : TryoutRepository.Bench(connection, id.Value)
            });
        });

        _router.On("tryout.createSession", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name") ?? "";

            var tierId = args.TryGetProperty("tierId", out var t) && t.ValueKind == JsonValueKind.Number
                ? t.GetInt64() : (long?)null;
            var tier = tierId is null ? null : connection.ExecuteScalar<string>(
                "SELECT name FROM tiers WHERE tier_id = @tierId;", new { tierId });

            var name = args.TryGetProperty("name", out var n) ? n.GetString() : null;
            var id = TryoutRepository.CreateSession(
                connection, own,
                string.IsNullOrWhiteSpace(name) ? $"{tier ?? "Tryout"} {DateTime.Now:d MMM}" : name!,
                tierId, tier, DateTime.UtcNow.ToString("O"));

            return Task.FromResult<object?>(new { sessionId = id });
        });

        _router.On("tryout.deleteSession", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            TryoutRepository.DeleteSession(connection, args.GetProperty("sessionId").GetInt64());
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("tryout.addPlayer", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var sessionId = args.GetProperty("sessionId").GetInt64();
            var name = (args.GetProperty("name").GetString() ?? "").Trim();
            if (name.Length == 0) return Task.FromResult<object?>(new { ok = false });

            // An exact pool name links the entry to a real player, which is what puts MMR and a
            // keeper round next to the note. Anything less certain is left unlinked rather than
            // guessed — a wrong link would price the pick incorrectly.
            string? rscId;
            if (args.TryGetProperty("rscId", out var r) && r.ValueKind == JsonValueKind.String)
            {
                rscId = r.GetString();
            }
            else
            {
                // Two players sharing a name is real, so an ambiguous match links to neither.
                var matches = connection.Query<string>(
                    "SELECT rsc_id FROM player_pool WHERE player_name = @name COLLATE NOCASE LIMIT 2;",
                    new { name }).ToList();
                rscId = matches.Count == 1 ? matches[0] : null;
            }

            TryoutRepository.AddParticipant(connection, sessionId, name, rscId);
            // Anyone brought to a tryout is someone the franchise is looking at, so they go
            // on the longlist too. Already being there is fine and changes nothing.
            if (SettingsRepository.Get(connection, "own_franchise_name") is { } ownFranchise)
                LonglistRepository.Add(connection, ownFranchise, rscId, name);
            var rounds = TryoutRepository.Regenerate(connection, sessionId);
            return Task.FromResult<object?>(new { ok = true, rounds });
        });

        _router.On("tryout.removePlayer", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var sessionId = args.GetProperty("sessionId").GetInt64();
            TryoutRepository.RemoveParticipant(connection, sessionId, args.GetProperty("seat").GetInt64());
            TryoutRepository.Regenerate(connection, sessionId);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("tryout.setResult", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            int? Score(string key) =>
                args.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

            TryoutRepository.SetResult(
                connection,
                args.GetProperty("sessionId").GetInt64(),
                args.GetProperty("rotation").GetInt64(),
                args.GetProperty("lobby").GetInt64(),
                Score("blue"), Score("orange"));
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("tryout.setNote", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            TryoutRepository.SetNote(
                connection, args.GetProperty("sessionId").GetInt64(),
                args.GetProperty("seat").GetInt64(),
                args.TryGetProperty("note", out var n) ? n.GetString() : null);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("tryout.setVerdict", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            TryoutRepository.SetVerdict(
                connection, args.GetProperty("sessionId").GetInt64(),
                args.GetProperty("seat").GetInt64(),
                args.TryGetProperty("verdict", out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString() : null);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("tryout.toShortlist", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");

            var sessionId = args.GetProperty("sessionId").GetInt64();
            var seat = args.GetProperty("seat").GetInt64();

            var person = TryoutRepository.Participants(connection, sessionId).FirstOrDefault(p => p.Seat == seat);
            if (person is null) return Task.FromResult<object?>(new { ok = false, reason = "not in the session" });

            // The shortlist is per tier, so one has to be chosen. The session's tier wins; if
            // the session has none, fall back to where the player currently sits in the pool.
            // Guessing wrong would file them under a team they can't play for.
            var tierId = connection.ExecuteScalar<long?>(
                "SELECT tier_id FROM tryout_sessions WHERE session_id = @sessionId;", new { sessionId })
                ?? connection.ExecuteScalar<long?>(
                    "SELECT tier_id FROM player_pool WHERE rsc_id = @rscId;", new { rscId = person.RscId });

            if (tierId is null)
                return Task.FromResult<object?>(new { ok = false, reason = "no tier — set one on the session" });

            var tierName = connection.ExecuteScalar<string>(
                "SELECT name FROM tiers WHERE tier_id = @tierId;", new { tierId });

            var added = ShortlistRepository.Add(
                connection, franchise, (int)tierId.Value, person.RscId, person.PlayerName, placed: false);

            return Task.FromResult<object?>(new { ok = true, added, tier = tierName, name = person.PlayerName });
        });

        _router.On("tryout.setRound", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            TryoutRepository.SetTargetRound(
                connection, args.GetProperty("sessionId").GetInt64(),
                args.GetProperty("seat").GetInt64(),
                args.TryGetProperty("round", out var r) && r.ValueKind == JsonValueKind.Number
                    ? r.GetInt64() : null);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("tryout.search", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var q = (args.GetProperty("query").GetString() ?? "").Trim();
            if (q.Length < 2) return Task.FromResult<object?>(new { results = Array.Empty<object>() });

            return Task.FromResult<object?>(new
            {
                results = connection.Query(
                    """
                    SELECT pp.rsc_id AS RscId, pp.player_name AS PlayerName,
                           pp.current_mmr AS Mmr, t.name AS Tier,
                           pp.contract_status AS ContractStatus, pp.keeper_round AS KeeperRound
                    FROM player_pool pp LEFT JOIN tiers t ON t.tier_id = pp.tier_id
                    WHERE pp.player_name LIKE @like
                    ORDER BY pp.current_mmr DESC LIMIT 12;
                    """, new { like = $"%{q}%" })
                    .Select(r => new
                    {
                        rscId = (string)r.RscId,
                        playerName = (string)r.PlayerName,
                        mmr = (double?)r.Mmr,
                        tier = (string?)r.Tier,
                        contractStatus = (string?)r.ContractStatus,
                        keeperRound = (long?)r.KeeperRound
                    }).ToList()
            });
        });

        _router.On("season.get", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var own = SettingsRepository.Get(connection, "own_franchise_name");

            var played = StandingsRepository.Seasons(connection);
            var current = AppConfig.SeasonOn(connection);

            // The current season belongs in the list even with no standings yet. It has a team
            // list and a fixture list from the moment the league publishes them, and those are
            // exactly what a GM wants during preseason — results only arrive weeks later.
            var seasons = played.Contains(current, StringComparer.OrdinalIgnoreCase)
                ? played
                : [current, .. played];

            if (seasons.Count == 0)
                return Task.FromResult<object?>(new { seasons = Array.Empty<string>(), ownFranchise = own });

            // No season asked for means the current one — the view follows the league forward on
            // its own, rather than sitting on the last season that happens to have results.
            var season = args.TryGetProperty("season", out var s) && s.ValueKind == JsonValueKind.String
                ? s.GetString()! : seasons[0];
            if (!seasons.Contains(season, StringComparer.OrdinalIgnoreCase)) season = seasons[0];

            // Has this season actually been played? Everything below turns on it: with standings
            // the teams and their records come from the results, and without them the team list
            // comes from the Contracts sheet, which is the only place that knows the CURRENT
            // tiering. Reading teams from last season's standings is what showed every team one
            // tier low and hid the one promoted into the new tier.
            var hasStandings = played.Contains(season, StringComparer.OrdinalIgnoreCase);

            var mine = string.IsNullOrWhiteSpace(own)
                ? []
                : hasStandings
                    ? StandingsRepository.Franchise(connection, season, own!)
                    : StandingsRepository.FranchiseTeams(connection, season, own!);

            var tiers = hasStandings
                ? StandingsRepository.Tiers(connection, season)
                : StandingsRepository.CurrentTiers(connection);

            // A tier must always be chosen: without one the league table returns every tier at
            // once, and since rank restarts per tier the result reads as one table with the
            // numbering going 1..10, 1..15. Default to a tier this franchise actually fields.
            var tier = args.TryGetProperty("tier", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString() : null;
            if (tier is null || !tiers.Contains(tier, StringComparer.OrdinalIgnoreCase))
                tier = mine.FirstOrDefault()?.Tier ?? tiers.FirstOrDefault();

            var all = hasStandings
                ? StandingsRepository.Standings(connection, season, own, tier)
                : StandingsRepository.CurrentTierTeams(connection, season, own, tier);

            return Task.FromResult<object?>(new
            {
                seasons,
                season,
                currentSeason = current,
                // Lets the view say "not started yet" rather than rendering a table of blank
                // records and leaving someone to wonder whether the sync is broken.
                hasStandings,
                ownFranchise = own,
                tiers,
                tier,
                rows = all,
                mine,
                scheduleSeasons = StandingsRepository.LoadedScheduleSeasons(connection)
            });
        });

        _router.On("season.schedule", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();

            var team = args.GetProperty("team").GetString() ?? "";

            // Fixtures come from the CURRENT season's schedule sheet, which is not necessarily the
            // season whose standings are on screen — during preseason the newest played season is
            // last year's while the fixture list is already this year's. Answering from the newest
            // fixture season held, rather than the selected one, is what lets a GM look at last
            // season's table and still see who they play next.
            var fixtureSeason = SeasonFixtureRepository.Seasons(connection).FirstOrDefault();
            var fixtures = fixtureSeason is null
                ? []
                : SeasonFixtureRepository.ForTeam(connection, fixtureSeason, team);

            var season = args.GetProperty("season").GetString() ?? "";

            return Task.FromResult<object?>(new
            {
                matches = StandingsRepository.Schedule(
                    connection, season, args.GetProperty("tier").GetString() ?? "", team),
                fixtureSeason,
                fixtures,
                players = StandingsRepository.TeamPlayers(
                    connection, season, team, AppConfig.SeasonOn(connection)),
                today = DateTime.Now.ToString("yyyy-MM-dd")
            });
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

        _router.On("board.get", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = SettingsRepository.Get(connection, "own_franchise_name");
            if (string.IsNullOrWhiteSpace(franchise))
                return Task.FromResult<object?>(new { franchiseName = (string?)null });

            // Only tiers this franchise fields a team in — the same rule the rest of the app
            // follows, so the tier picker can't offer a tier you don't play.
            var tiers = connection.Query(
                """
                SELECT t.tier_id AS TierId, t.name AS Name FROM teams tm
                JOIN tiers t ON t.tier_id = tm.tier_id
                JOIN franchises f ON f.franchise_id = tm.franchise_id
                WHERE f.franchise_name = @franchise
                ORDER BY t.rank_order;
                """, new { franchise })
                .Select(r => new { tierId = (long)r.TierId, name = (string)r.Name }).ToList();

            return Task.FromResult<object?>(new
            {
                franchiseName = franchise,
                categories = TradeBoardRepository.Categories,
                tiers,
                entries = TradeBoardRepository.List(connection, franchise!)
            });
        });

        // What the "+ add" picker offers: your own picks, laid out the way the Trade tab lays
        // them out, plus your rostered players for the Players lane.
        _router.On("board.options", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");

            var picks = TradeInventoryRepository.ForFranchise(connection, franchise, AppConfig.SeasonOn(connection));

            var players = connection.Query(
                """
                SELECT pp.player_name AS PlayerName, pp.tier_id AS TierId, t.name AS Tier,
                       t.rank_order AS TierRank, pp.current_mmr AS Mmr, pp.keeper_round AS KeeperRound
                FROM player_pool pp
                JOIN tiers t ON t.tier_id = pp.tier_id
                WHERE pp.franchise_name = @franchise
                ORDER BY t.rank_order, pp.current_mmr DESC;
                """, new { franchise })
                .Select(r => new
                {
                    playerName = (string)r.PlayerName,
                    tierId = (long)r.TierId,
                    tier = (string)r.Tier,
                    mmr = (double?)r.Mmr,
                    keeperRound = (long?)r.KeeperRound
                }).ToList();

            // Only lanes and picks matter here; the board's own entries come from board.get.
            return Task.FromResult<object?>(new
            {
                nextSeason = SeasonNumber.Next(AppConfig.SeasonOn(connection)),
                picks,
                players
            });
        });

        _router.On("board.add", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchise = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");

            var entryId = TradeBoardRepository.Add(
                connection, franchise,
                args.GetProperty("tierId").GetInt32(),
                args.GetProperty("category").GetString() ?? "",
                args.GetProperty("text").GetString() ?? "",
                round: args.TryGetProperty("round", out var r) && r.ValueKind != JsonValueKind.Null
                    ? r.GetInt32() : null,
                overallNumber: args.TryGetProperty("overallNumber", out var o) && o.ValueKind != JsonValueKind.Null
                    ? o.GetInt32() : null);
            return Task.FromResult<object?>(new { entryId });
        });

        _router.On("board.update", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            TradeBoardRepository.Update(
                connection,
                args.GetProperty("entryId").GetInt64(),
                text: args.TryGetProperty("text", out var t) ? t.GetString() : null,
                note: args.TryGetProperty("note", out var n) ? (n.GetString() ?? "") : null,
                tierId: args.TryGetProperty("tierId", out var ti) ? ti.GetInt32() : null,
                category: args.TryGetProperty("category", out var c) ? c.GetString() : null);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("board.remove", args =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            TradeBoardRepository.Remove(connection, args.GetProperty("entryId").GetInt64());
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("trade.players", args =>
        {
            var query = (args.TryGetProperty("query", out var q) ? q.GetString() : null)?.Trim() ?? "";
            if (query.Length < 2) return Task.FromResult<object?>(new { results = Array.Empty<object>() });

            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var mine = SettingsRepository.Get(connection, "own_franchise_name")
                ?? throw new InvalidOperationException("No franchise selected in Settings.");
            var theirs = args.TryGetProperty("partner", out var p) ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(theirs))
                theirs = SettingsRepository.Get(connection, "trade_partner");
            if (string.IsNullOrWhiteSpace(theirs))
                return Task.FromResult<object?>(new { results = Array.Empty<object>() });

            return Task.FromResult<object?>(new
            {
                results = TradeInventoryRepository.SearchTradablePlayers(connection, mine, theirs!, query)
            });
        });

        _router.On("trade.text", args =>
        {
            // The two sides are built in the UI; this turns them into the committee message.
            TradeSide Side(JsonElement e) => new(
                ReceivingGm: e.GetProperty("receivingGm").GetString() ?? "",
                Picks: e.GetProperty("picks").EnumerateArray().Select(p => new TradePickItem(
                    (Tier)p.GetProperty("tierId").GetInt32(),
                    p.GetProperty("round").GetInt32(),
                    p.GetProperty("overallNumber").GetInt32())).ToList(),
                Players: e.TryGetProperty("players", out var pls)
                    ? pls.EnumerateArray().Select(p => new TradePlayerItem(
                        p.GetProperty("playerName").GetString() ?? "",
                        p.TryGetProperty("discordId", out var d) ? d.GetString() : null,
                        p.GetProperty("destinationTeam").GetString() ?? "")).ToList()
                    : [],
                Futures: e.GetProperty("futures").EnumerateArray().Select(f => new TradeFutureItem(
                    f.GetProperty("originatingGm").GetString() ?? "",
                    f.GetProperty("season").GetString() ?? "",
                    (Tier)f.GetProperty("tierId").GetInt32(),
                    f.GetProperty("round").GetInt32())).ToList());

            var text = TradeText.Build(Side(args.GetProperty("sideA")), Side(args.GetProperty("sideB")));
            return Task.FromResult<object?>(new { text });
        });

        _router.On("settings.credential", _ => Task.FromResult<object?>(CredentialState()));

        _router.On("settings.pickCredential", _ =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Pick the league's Google service-account key",
                Filter = "Service account key (*.json)|*.json|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
                return Task.FromResult<object?>(CredentialState("cancelled"));

            if (!AppConfig.LooksLikeServiceAccountKey(dialog.FileName, out var problem))
                return Task.FromResult<object?>(CredentialState(problem));

            try
            {
                AppConfig.EnsureAppDataDirExists();
                File.Copy(dialog.FileName, AppConfig.ServiceAccountKeyPath, overwrite: true);
            }
            catch (Exception ex)
            {
                return Task.FromResult<object?>(CredentialState($"Could not save the key: {ex.Message}"));
            }

            return Task.FromResult<object?>(CredentialState());
        });

        _router.On("settings.getFlags", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            return Task.FromResult<object?>(new
            {
                tierMakerOutdated = AppConfig.TierMakerOutdated(connection),
                keeperSource = SettingsRepository.Get(connection, "keeper_source")
            });
        });

        _router.On("settings.setTierMakerOutdated", args =>
        {
            var value = args.GetProperty("value").GetBoolean();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            SettingsRepository.Set(connection, AppConfig.TierMakerOutdatedKey, value ? "true" : "false");
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("settings.getSheets", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var sheets = AppConfig.SheetSettings.Select(kv => new
            {
                key = kv.Key,
                label = kv.Value.Label,
                hint = kv.Value.Hint,
                value = SettingsRepository.Get(connection, kv.Key) ?? kv.Value.Default
            }).ToList();
            return Task.FromResult<object?>(new { sheets });
        });

        _router.On("settings.setSheet", args =>
        {
            var key = args.GetProperty("key").GetString() ?? throw new ArgumentException("key required");
            if (!AppConfig.SheetSettings.ContainsKey(key)) throw new ArgumentException($"unknown sheet setting '{key}'");
            var value = (args.GetProperty("value").GetString() ?? string.Empty).Trim();
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            SettingsRepository.Set(connection, key, value);
            return Task.FromResult<object?>(new { ok = true });
        });

        _router.On("franchises.list", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var franchises = connection.Query(
                "SELECT franchise_name AS FranchiseName, gm_display_name AS GmDisplayName FROM franchises ORDER BY franchise_name;")
                .Select(r => new { franchiseName = (string)r.FranchiseName, gmDisplayName = (string?)r.GmDisplayName })
                .ToList();
            return Task.FromResult<object?>(new { franchises });
        });

        _router.On("roster.get", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            return Task.FromResult<object?>(new
            {
                view = RosterViewRepository.Load(connection),
                // Whether there's any synced data at all. Decides whether a first-time user is
                // told to sync or just to pick their franchise from a seeded database.
                hasLeagueData = connection.ExecuteScalar<long>("SELECT COUNT(*) FROM franchises;") > 0
            });
        });

        _router.On("settings.get", _ =>
        {
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            var ownFranchiseName = SettingsRepository.Get(connection, "own_franchise_name");
            return Task.FromResult<object?>(new { ownFranchiseName });
        });

        _router.On("settings.setFranchise", args =>
        {
            var name = args.GetProperty("name").GetString() ?? throw new ArgumentException("name is required");
            using var connection = new SqliteConnection(AppConfig.ConnectionString);
            connection.Open();
            SettingsRepository.Set(connection, "own_franchise_name", name);
            return Task.FromResult<object?>(new { ok = true });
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
        _ = _sync.RunAutomaticAsync(SyncProgressReporter(), _shutdown.Token);
    }

    private static object CredentialState(string? problem = null) => new
    {
        present = AppConfig.HasServiceAccountKey,
        email = AppConfig.ServiceAccountEmail(),
        fileName = AppConfig.ServiceAccountFileName,
        problem
    };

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
