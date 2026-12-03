using Dapper;
using GMHub.Core.Domain;
using GMHub.Data.Repositories;
using GMHub.Sync.Mappers;
using Microsoft.Data.Sqlite;

namespace GMHub.Sync;

/// <summary>
/// Spreadsheet IDs are configuration, not constants — each GM points the app at their
/// league's own sheets from Settings. Nothing here reads the Franchise Hub: every dataset
/// comes from the sheet that owns it.
/// </summary>
public sealed record SyncOptions(
    string ContractsSpreadsheetId,
    string TierMakerSpreadsheetId,
    string RpvSpreadsheetId,
    string DraftBoardSpreadsheetId,
    string Season)
{
    public string FranchisesRange { get; init; } = "Franchises!A1:C60";
    public string TeamsRange { get; init; } = "Teams!A1:F400";
    /// <summary>Drive folder holding one SBV/RPV spreadsheet per season. When set, every
    /// season in it is loaded and a new season needs no config change. Empty falls back to
    /// <see cref="RpvSpreadsheetId"/> alone.</summary>
    public string? SbvFolderId { get; init; }

    /// <summary>
    /// Drive folder holding one RPV spreadsheet per season. The RPV sheets are a different
    /// family from the season sheets and are the ONLY source for demos and the accolade counts,
    /// so without this those columns stay empty everywhere in the app.
    /// </summary>
    public string? RpvFolderId { get; init; }

    public string ContractsRange { get; init; } = "Contracts!A1:K2000";
    public string TierMakerRange { get; init; } = "A1:L2000";

    /// <summary>
    /// During preseason the Tier Maker goes stale while the new tiering is being built. When
    /// this is set the Tier Maker is not read at all, and keeper rounds / tiers / effective
    /// MMR come from the Contracts sheet's Count/Keeper tab instead — same column layout,
    /// different owner.
    /// </summary>
    public bool TierMakerOutdated { get; init; }

    public string CountKeeperRange { get; init; } = "Count/Keeper!A1:G6000";
    /// <summary>Team counts per tier — the Count/Keeper tab carries no tier table, so this
    /// supplies it when the Tier Maker is skipped.</summary>
    public string TierDefsRange { get; init; } = "Tiers!A1:H15";
    /// <summary>The whole "Player Stats" tab, by name rather than an A1 range: newer season
    /// sheets are 48 columns wide, older ones narrower, and Sheets rejects a range that runs
    /// past the grid instead of clamping it. Columns are found by header name.</summary>
    public string SbvPlayerStatsRange { get; init; } = "Player Stats";
    /// <summary>
    /// The RPV per-player tab, tried in order — it was renamed between sheet generations.
    /// S23 onward call it "Stats"; S22 and earlier call it "Raw_Stats". Only the RPV sheets
    /// carry demos and the accolade counts (Cycles / Hat Tricks / Playmakers / Saviors); the
    /// season sheets supply everything else.
    /// </summary>
    public IReadOnlyList<string> RpvStatsRanges { get; init; } = ["Stats", "Raw_Stats"];

    /// <summary>The RPV sheet's tab holding each player's IDR and RPV, one row per tier.</summary>
    public string RpvAggregateRange { get; init; } = "Aggregate RPV";

    /// <summary>The tab of a season's RPV sheet holding the MMR players carried that season.</summary>
    public string RpvContractsRange { get; init; } = "Contracts";
    /// <summary>Team-level records, on the same season sheet as "Player Stats".</summary>
    public string TeamStatsRange { get; init; } = "Team Stats";
    /// <summary>
    /// The per-game log, tried in order — the tab was renamed between sheet generations. Only
    /// the modern layout carries an opponent and a match number, so on an older sheet the read
    /// succeeds and the mapper then declines it; that is a normal outcome, not a failure.
    /// </summary>
    public IReadOnlyList<string> GameLogRanges { get; init; } = ["game_Data", "Imported Game Data", "Game Data"];
    public string PicksRange { get; init; } = "Picks!A1:H2000";

    /// <summary>
    /// The league's member registry — RSC ID to Discord ID. Its own spreadsheet, and stable:
    /// the trade message pings players by Discord ID, so without this a trade involving a
    /// player falls back to a bare name.
    /// </summary>
    public string MembersSpreadsheetId { get; init; } = string.Empty;
    public string MembersRange { get; init; } = "Members!A1:D16000";

    /// <summary>
    /// The NEXT season's futures live in their own spreadsheet, as a log of trades. The Draft
    /// Layout's own "Futures" tab is the PREVIOUS season's futures as they resolved into the
    /// current draft — history, not tradeable inventory — so it is deliberately not read.
    /// Empty means no futures trades are applied and every franchise shows its guaranteed slate.
    /// </summary>
    public string FuturesSpreadsheetId { get; init; } = string.Empty;
    public string FuturesLogRange { get; init; } = "A1:K500";

    /// <summary>
    /// The league's schedule sheet for the current season — one tab per tier, each an opponent
    /// grid. Its own spreadsheet, replaced wholesale each season, which is why it is configurable
    /// rather than derived: the ID changes every year and nothing in the other sheets points at it.
    /// Empty means no fixtures are loaded and the season view shows results only.
    /// </summary>
    public string ScheduleSpreadsheetId { get; init; } = string.Empty;

    /// <summary>Futures are traded for the season after this one: "S27" -> 28.</summary>
    public int NextSeasonNumber =>
        int.TryParse(Season.TrimStart('S', 's'), out var n) ? n + 1 : 0;
}

/// <param name="SbvNote">What the SBV step actually did — which seasons were pulled and how
/// many were already stored. Historical seasons are not re-read, so this is how a run reports
/// that it skipped most of the work on purpose rather than silently doing nothing.</param>
public sealed record SyncRunResult(
    IReadOnlyList<string> TabsSynced,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors,
    string? SbvSeason,
    string? SbvNote = null,
    string? FuturesNote = null,
    string? StandingsNote = null,
    string? RpvNote = null,
    string? FixturesNote = null,
    /// <summary>The season this run decided it was, read from the sheets' own titles.</summary>
    string? Season = null);

/// <summary>Which tiers a franchise fields a team in — what earns its guaranteed futures.</summary>
internal sealed class TeamTier
{
    public long FranchiseId { get; set; }
    public long TierId { get; set; }
}

/// <summary>
/// Where a sync has got to. <paramref name="Step"/> counts from 1 and reaches
/// <paramref name="TotalSteps"/> when the last dataset is done.
///
/// The SBV step reads one spreadsheet per season — around twenty of them, far longer than
/// everything else combined — so it reports its own progress through
/// <paramref name="SubDone"/> / <paramref name="SubTotal"/>. A bar that only counted steps
/// would sit still for most of the sync.
/// </summary>
/// <param name="SubTotal">0 when the step has no sub-steps, or before the count is known.</param>
public sealed record SyncProgress(int Step, int TotalSteps, string Label, int SubDone = 0, int SubTotal = 0)
{
    /// <summary>Overall completion, 0-1, with any sub-step progress folded in.</summary>
    public double Fraction
    {
        get
        {
            var within = SubTotal > 0 ? Math.Clamp((double)SubDone / SubTotal, 0, 1) : 0;
            return Math.Clamp((Step - 1 + within) / Math.Max(1, TotalSteps), 0, 1);
        }
    }
}

/// <param name="folderClient">Optional. When supplied, every season's SBV sheet sitting in
/// the same Drive folder is loaded, not just the configured one.</param>
public sealed class SyncOrchestrator(
    ISheetsClient sheetsClient, string connectionString, SyncOptions options, IFolderClient? folderClient = null)
{
    /// <summary>Datasets pulled per run, in order — the denominator for progress reporting.</summary>
    public const int TotalSteps = 11;

    /// <summary>
    /// Where the season discovered from the sheets is stored, so the app reads the same answer the
    /// last sync arrived at rather than a constant compiled into the build.
    /// </summary>
    public const string CurrentSeasonKey = "current_season";

    /// <param name="progress">Optional. Reported once when each dataset starts, and again for
    /// each season inside the SBV step.</param>
    public async Task<SyncRunResult> RunAsync(
        IProgress<SyncProgress>? progress = null, CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var errors = new List<string>();
        var tabsSynced = new List<string>();
        var syncedAt = DateTime.UtcNow.ToString("O");
        string? sbvSeason = null;
        string? sbvNote = null;
        string? futuresNote = null;
        string? standingsNote = null;
        string? rpvNote = null;
        string? fixturesNote = null;
        string? resolvedSeason = null;
        var step = 0;

        // Filled in by the season step and reused by the standings step, so the Drive folder is
        // listed once per run rather than once per dataset that happens to live on those sheets.
        var seasonSheets = new List<(FolderSheet Sheet, string Season)>();
        string? newestSeason = null;

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        // Local rather than static so each dataset advances the step counter itself: the
        // count can never drift out of step with the calls below.
        async Task TrySync(string tabName, Func<Task> work)
        {
            step++;
            progress?.Report(new SyncProgress(step, TotalSteps, tabName));
            try
            {
                await work();
                tabsSynced.Add(tabName);
            }
            catch (Exception ex)
            {
                errors.Add($"{tabName}: {ex.Message}");
            }
        }

        // WHICH SEASON IS IT? Asked before anything else, because almost every table below is
        // keyed by season and getting it wrong writes this year's data under last year's name.
        //
        // The league names its sheets for the season they belong to, so the sheets are the
        // authority rather than a constant in the code that has to be remembered every year. The
        // configured value is only a fallback for the first run, or for a sheet that has been
        // renamed into something unrecognisable.
        var season = options.Season;
        try
        {
            var contractsTitle = await sheetsClient.GetTitleAsync(options.ContractsSpreadsheetId, ct);
            if (SeasonNumber.FromTitle(contractsTitle) is { } discovered)
            {
                season = SeasonNumber.Format(discovered);
                if (!string.Equals(season, options.Season, StringComparison.OrdinalIgnoreCase))
                    warnings.Add(
                        $"season: the Contracts sheet is titled \"{contractsTitle}\", so this run is "
                        + $"treating the current season as {season} (was {options.Season}).");
            }
            else
            {
                warnings.Add(
                    $"season: could not read a season from the Contracts sheet's title "
                    + $"(\"{contractsTitle}\") — staying on {season}.");
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"season: could not read the Contracts sheet's title — staying on {season}. ({ex.Message})");
        }

        // The futures sheet is named for the season its picks are FOR, which is the season after
        // this one. Disagreement means one of the two sheets is stale, and since futures drive
        // trade values it is worth saying rather than quietly using both.
        if (!string.IsNullOrWhiteSpace(options.FuturesSpreadsheetId))
        {
            try
            {
                var futuresTitle = await sheetsClient.GetTitleAsync(options.FuturesSpreadsheetId, ct);
                var expected = SeasonNumber.Parse(SeasonNumber.Next(season));
                if (SeasonNumber.FromTitle(futuresTitle) is { } futuresSeason && futuresSeason != expected)
                    warnings.Add(
                        $"season: futures sheet is titled \"{futuresTitle}\" but the current season is "
                        + $"{season}, so futures were expected for {SeasonNumber.Next(season)}.");
            }
            catch { /* the futures step reports its own failures */ }
        }

        SettingsRepository.Set(connection, CurrentSeasonKey, season);
        resolvedSeason = season;

        // Franchises first: the canonical franchise<->GM mapping other tabs resolve against.
        await TrySync("Franchises", async () =>
        {
            var grid = await sheetsClient.GetValuesAsync(options.ContractsSpreadsheetId, options.FranchisesRange, ct);
            var (franchises, w) = FranchisesMapper.Parse(grid);
            warnings.AddRange(w);

            using var tx = connection.BeginTransaction();
            foreach (var f in franchises)
                FranchiseRepository.Upsert(connection, tx, f.FranchiseName, f.GmDisplayName, f.Prefix);
            tx.Commit();
        });

        await TrySync("Teams", async () =>
        {
            var grid = await sheetsClient.GetValuesAsync(options.ContractsSpreadsheetId, options.TeamsRange, ct);
            var (teams, w) = TeamsMapper.Parse(grid);
            warnings.AddRange(w);

            using var tx = connection.BeginTransaction();
            foreach (var team in teams)
            {
                var franchiseId = FranchiseRepository.Upsert(connection, tx, team.FranchiseName);
                var teamId = TeamRepository.Upsert(connection, tx, franchiseId, team.Tier, team.TeamName);
                TeamRepository.ReplaceCap(connection, tx, teamId, season, team.TierCap, team.CapRemaining, syncedAt);
                // The Teams tab is also where each tier's cap is defined league-wide.
                TierDefRepository.UpsertCap(connection, tx, team.Tier, team.TierCap, syncedAt);
            }
            tx.Commit();
        });

        await TrySync("Contracts", async () =>
        {
            var grid = await sheetsClient.GetValuesAsync(options.ContractsSpreadsheetId, options.ContractsRange, ct);
            var (players, w) = ContractsMapper.Parse(grid);
            warnings.AddRange(w);

            using var tx = connection.BeginTransaction();
            PlayerPoolRepository.ReplaceAll(connection, tx, players.Select(p => new PoolRow(
                p.RscId, p.PlayerName, p.FranchiseName, p.TeamName, (int?)p.Tier,
                p.BaseMmr, p.CurrentMmr, p.ContractStatus, p.ContractLength, p.IsCaptain)), syncedAt);
            tx.Commit();
        });

        // Runs after Contracts so there are pool rows to stamp. Only players actually in the
        // pool get an ID; the registry's full history stays out of the app.
        await TrySync("Discord IDs", async () =>
        {
            if (string.IsNullOrWhiteSpace(options.MembersSpreadsheetId))
            {
                warnings.Add("No member registry configured, so trade messages will name players "
                    + "without pinging them. Set it in Settings.");
                return;
            }

            var grid = await sheetsClient.GetValuesAsync(
                options.MembersSpreadsheetId, options.MembersRange, ct);
            var (members, w) = PlayerDiscordMapper.Parse(grid);
            warnings.AddRange(w);
            if (members.Count == 0) return;

            using var tx = connection.BeginTransaction();
            PlayerPoolRepository.ApplyDiscordIds(connection, tx,
                members.Select(m => (m.RscId, m.DiscordId)));
            tx.Commit();

            var covered = connection.ExecuteScalar<long>(
                "SELECT COUNT(*) FROM player_pool WHERE discord_id IS NOT NULL;");
            var total = connection.ExecuteScalar<long>("SELECT COUNT(*) FROM player_pool;");
            if (covered < total)
                warnings.Add($"{total - covered} of {total} players have no Discord ID in the registry — "
                    + "those show as a plain name in trade messages.");
        });

        // Runs after Contracts: enriches the same pool rows with keeper round, tier and
        // effective MMR. The source depends on whether the Tier Maker is current.
        var keeperSourceLabel = options.TierMakerOutdated
            ? "Contracts · Count/Keeper"
            : "Tier Maker";

        await TrySync(keeperSourceLabel, async () =>
        {
            IReadOnlyList<IReadOnlyList<string>> grid;
            IReadOnlyList<TierDef> tierDefs;

            if (options.TierMakerOutdated)
            {
                grid = await sheetsClient.GetValuesAsync(options.ContractsSpreadsheetId, options.CountKeeperRange, ct);
                // Count/Keeper has no tier table beside it, so team counts come from the
                // Contracts sheet's own Tiers tab.
                var tierGrid = await sheetsClient.GetValuesAsync(options.ContractsSpreadsheetId, options.TierDefsRange, ct);
                var (defs, dw) = TierDefsMapper.Parse(tierGrid);
                warnings.AddRange(dw);
                tierDefs = defs;
            }
            else
            {
                grid = await sheetsClient.GetValuesAsync(options.TierMakerSpreadsheetId, options.TierMakerRange, ct);
                tierDefs = [];
            }

            var (tmPlayers, embeddedTiers, w) = TierMakerMapper.Parse(grid);
            warnings.AddRange(w);
            if (tierDefs.Count == 0) tierDefs = embeddedTiers;

            using var tx = connection.BeginTransaction();
            foreach (var d in tierDefs)
                TierDefRepository.UpsertDefinition(connection, tx, d.Tier, d.TeamCount, d.MaxMmr, d.MinMmr, syncedAt);

            PlayerPoolRepository.ApplyTierMaker(connection, tx, tmPlayers.Select(p =>
                new TierMakerRow(p.RscId, p.PlayerName, p.BaseMmr, p.EffectiveMmr, (int?)p.Tier,
                    p.KeeperRound, p.CountRound)), syncedAt,
                // Only a current Tier Maker may replace the MMR on screen. Count/Keeper is
                // the previous tiering, so its MMR would be a step backwards.
                mmrIsCurrent: !options.TierMakerOutdated);
            tx.Commit();

            // Recorded so the UI can state which tiering the keeper rounds came from.
            SettingsRepository.Set(connection, "keeper_source", keeperSourceLabel);
        });

        await TrySync("Draft picks", async () =>
        {
            var grid = await sheetsClient.GetValuesAsync(options.DraftBoardSpreadsheetId, options.PicksRange, ct);
            var (picks, w) = DraftPicksMapper.ParseCurrent(grid);
            warnings.AddRange(w);
            if (picks.Count == 0) return;

            using var tx = connection.BeginTransaction();
            var byFranchise = FranchiseRepository.BuildFranchiseNameLookup(connection, tx);
            var byGm = FranchiseRepository.BuildGmNameLookup(connection, tx);
            var unresolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int? Resolve(string? franchiseName, string? gmName)
            {
                if (franchiseName is not null && byFranchise.TryGetValue(franchiseName, out var fid)) return fid;
                if (gmName is not null && byGm.TryGetValue(gmName, out var gid)) return gid;
                var label = franchiseName ?? gmName;
                if (label is not null) unresolved.Add(label);
                return null;
            }

            DraftPickRepository.ReplaceForSeason(connection, tx, season, picks.Select(p => new PickRow(
                (int)p.Tier, p.Round, p.OverallNumber, p.WithinRoundPosition,
                Resolve(null, p.OriginGm),
                Resolve(p.OwnerFranchise, p.OwnerGm),
                IsFuture: false, p.KeeperNote)), isFuture: false, syncedAt);
            tx.Commit();

            if (unresolved.Count > 0)
                warnings.Add($"Draft picks: could not match {unresolved.Count} owner/origin name(s) to a franchise ({string.Join(", ", unresolved.Take(5))}).");
        });

        // Next season's futures are a LOG of trades, not a table of who owns what. So the
        // slate is built here rather than read: everyone starts with the rounds the league
        // guarantees them, and each ratified trade moves one pick from that baseline.
        await TrySync("Future picks", async () =>
        {
            using var tx = connection.BeginTransaction();

            // Baseline. A franchise is guaranteed rounds 1-5 in every tier it fields a team
            // in, owned by itself.
            var owners = new Dictionary<(int Tier, int Round, int Origin), int>();
            foreach (var pair in connection.Query<TeamTier>(
                "SELECT franchise_id AS FranchiseId, tier_id AS TierId FROM teams;", transaction: tx))
            {
                for (var round = 1; round <= PickValuation.MaxFutureRound; round++)
                    owners[((int)pair.TierId, round, (int)pair.FranchiseId)] = (int)pair.FranchiseId;
            }

            var applied = 0;
            var pending = 0;

            if (string.IsNullOrWhiteSpace(options.FuturesSpreadsheetId))
            {
                warnings.Add("No futures sheet configured, so every franchise shows its guaranteed "
                    + "rounds 1-5 with no trades applied. Set it in Settings.");
            }
            else
            {
                var grid = await sheetsClient.GetValuesAsync(
                    options.FuturesSpreadsheetId, options.FuturesLogRange, ct);
                var (transfers, w) = FuturesLogMapper.Parse(grid, (SeasonNumber.Parse(season) + 1 ?? 0));
                warnings.AddRange(w);

                var gmToFranchise = FranchiseRepository.BuildGmNameLookup(connection, tx);
                var gmNames = gmToFranchise.Keys.ToList();

                // Applied in sheet order, because a pick can change hands more than once —
                // A trades it to B on the 18th, B trades it on to C on the 20th.
                foreach (var t in transfers)
                {
                    if (!t.Verified)
                    {
                        pending++;
                        continue;
                    }

                    var originName = FuturesLogMapper.ResolveGm(t.OriginGm, gmNames);
                    var receiverName = FuturesLogMapper.ResolveGm(t.ReceivingGm, gmNames);
                    if (originName is null || receiverName is null)
                    {
                        warnings.Add($"Futures log row {t.SheetRow}: don't recognise "
                            + $"{(originName is null ? $"'{t.OriginGm}'" : $"'{t.ReceivingGm}'")} as a GM — "
                            + $"\"{t.RawText}\" not applied.");
                        continue;
                    }

                    var key = ((int)t.Tier, t.Round, gmToFranchise[originName]);
                    if (!owners.ContainsKey(key))
                    {
                        warnings.Add($"Futures log row {t.SheetRow}: {originName} has no {t.Tier} team, "
                            + $"so there's no {t.Tier} round {t.Round} to trade — \"{t.RawText}\" not applied.");
                        continue;
                    }

                    owners[key] = gmToFranchise[receiverName];
                    applied++;
                }
            }

            // Stored under the CURRENT season, which is how the rest of the app scopes a
            // pick; what they're actually for is next season, and the UI labels them so.
            DraftPickRepository.ReplaceForSeason(connection, tx, season,
                owners.Select(kv => new PickRow(
                    kv.Key.Tier, kv.Key.Round, null, null,
                    OriginFranchiseId: kv.Key.Origin,
                    OwningFranchiseId: kv.Value,
                    IsFuture: true, KeeperNote: null)),
                isFuture: true, syncedAt);
            tx.Commit();

            futuresNote = $"{owners.Count} futures, {applied} trade(s) applied"
                + (pending > 0 ? $", {pending} awaiting verification" : "");
        });

        // Every season's RPV/SBV sheet in the same Drive folder gets loaded, so a player
        // missing from the newest season falls back to the last season they appear in.
        // A new season showing up in that folder is picked up with no config change.
        await TrySync("SBV seasons", async () =>
        {
            var sheets = new List<FolderSheet>();
            if (folderClient is not null)
            {
                // Prefer an explicit folder; otherwise try to derive it from the known sheet.
                var lookupId = string.IsNullOrWhiteSpace(options.SbvFolderId)
                    ? options.RpvSpreadsheetId
                    : options.SbvFolderId!;
                try
                {
                    sheets.AddRange(await folderClient.ListSiblingSpreadsheetsAsync(lookupId, ct));
                    if (sheets.Count == 0 && string.IsNullOrWhiteSpace(options.SbvFolderId))
                        warnings.Add("The SBV sheet's folder isn't visible to the service account, so only that one sheet was read. Share the folder (or set the SPV group folder in Settings) to load earlier seasons.");
                }
                catch (Exception ex)
                {
                    warnings.Add($"Could not list the SBV folder ({ex.Message}) — falling back to the configured sheet alone.");
                }
            }
            if (sheets.Count == 0)
                sheets.Add(new FolderSheet(options.RpvSpreadsheetId, await sheetsClient.GetTitleAsync(options.RpvSpreadsheetId, ct) ?? ""));

            // Titles are resolved to seasons before anything is read, so "newest" is known up
            // front and the work list can be trimmed against what's already stored.
            var candidates = new List<(FolderSheet Sheet, string Season)>();
            foreach (var sheet in sheets)
            {
                if (SbvSheetMapper.IsExcludedTitle(sheet.Title))
                {
                    warnings.Add(SbvSheetMapper.IsPreseasonTitle(sheet.Title)
                        ? $"Skipped '{sheet.Title}' — preseason is its own competition, not this season's record."
                        : $"Skipped '{sheet.Title}' — looks like a test copy, not a real season.");
                    continue;
                }

                var seasonLabel = SbvSheetMapper.SeasonFromTitle(sheet.Title);
                if (seasonLabel is null) continue; // not a season sheet — skip quietly

                // Two sheets claiming one season is not something to resolve quietly. Each is
                // stored under the season as its key, so the second silently replaces the first
                // and which one survives comes down to the order the folder happened to list
                // them in. One sheet is kept, deterministically, and the clash is reported.
                var clash = candidates.FirstOrDefault(c =>
                    string.Equals(c.Season, seasonLabel, StringComparison.OrdinalIgnoreCase));
                if (clash.Sheet is not null)
                {
                    var keep = string.CompareOrdinal(clash.Sheet.Title, sheet.Title) <= 0 ? clash.Sheet : sheet;
                    var drop = ReferenceEquals(keep, clash.Sheet) ? sheet : clash.Sheet;
                    warnings.Add(
                        $"{seasonLabel}: two sheets claim this season — '{clash.Sheet.Title}' and "
                        + $"'{sheet.Title}'. Reading '{keep.Title}' and ignoring '{drop.Title}'.");

                    if (!ReferenceEquals(keep, clash.Sheet))
                    {
                        candidates.Remove(clash);
                        candidates.Add((sheet, seasonLabel));
                    }
                    continue;
                }

                candidates.Add((sheet, seasonLabel));
            }

            var newest = candidates
                .OrderByDescending(c => SbvRepository.SeasonNumber(c.Season) ?? -1)
                .Select(c => c.Season)
                .FirstOrDefault();

            seasonSheets.AddRange(candidates);
            newestSeason = newest;

            // A finished season's SBV never changes, so re-reading twenty spreadsheets every
            // sync buys nothing and costs most of the run. Anything already stored is left
            // alone; only genuinely new seasons are pulled. The newest sheet is always
            // re-read, because that's the one that can still be gaining games.
            // SBV and the Stats tab live on the SAME season sheet, so they're pulled in one
            // pass over the folder. Each is skipped independently: adding stats to a database
            // that already has 21 seasons of SBV re-reads the Stats tab only.
            var storedSbv = SbvRepository.LoadedSeasons(connection).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var storedStats = PlayerStatsRepository.LoadedSeasons(connection).ToHashSet(StringComparer.OrdinalIgnoreCase);

            bool NeedsSbv(string season) => season == newest || !storedSbv.Contains(season);
            bool NeedsStats(string season) => season == newest || !storedStats.Contains(season);

            // Kept up to date as seasons land, so a duplicate is caught against seasons stored
            // earlier in this same run as well as ones already in the database.
            var statFingerprints = PlayerStatsRepository.StoredFingerprints(connection)
                .ToDictionary(kv => kv.Key, kv => kv.Value);

            var sbvGamesFingerprints = SbvRepository.StoredGamesFingerprints(connection)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

            var toRead = candidates
                .Where(c => NeedsSbv(c.Season) || NeedsStats(c.Season))
                .OrderByDescending(c => SbvRepository.SeasonNumber(c.Season) ?? -1)
                .ToList();

            // Counted per DATASET, not per sheet: a season whose SBV is stored but whose stats
            // aren't is still visited, and reporting it as "re-read" would misstate the saving.
            var reused = candidates.Count(c => !NeedsSbv(c.Season));

            var loaded = new List<(string Season, int Count)>();
            var statSeasons = 0;
            var done = 0;
            foreach (var (sheet, season) in toRead)
            {
                // Reported before the read, so the label names the season being fetched
                // rather than the one that just finished.
                progress?.Report(new SyncProgress(
                    step, TotalSteps, $"Season data · {season}", done++, toRead.Count));

                // ONE read serves both datasets: SBV and the full stat line live on the same
                // "Player Stats" tab, 48 columns wide. Reading it twice would double the
                // slowest step in the sync for nothing.
                IReadOnlyList<IReadOnlyList<string>> grid;
                try
                {
                    grid = await sheetsClient.GetValuesAsync(sheet.SpreadsheetId, options.SbvPlayerStatsRange, ct);
                }
                catch (Exception ex)
                {
                    warnings.Add($"{season}: could not read '{sheet.Title}' ({ex.Message}) — skipped.");
                    grid = [];
                }
                if (grid.Count == 0) continue;

                if (NeedsSbv(season))
                {
                    var (snapshots, w) = SbvSheetMapper.Parse(grid);
                    warnings.AddRange(w.Select(x => $"{season}: {x}"));
                    if (snapshots.Count == 0)
                    {
                        // Said out loud, because a season that silently yields nothing looks
                        // identical to one that was never in the folder. Nothing is stored for
                        // it, so the next sync retries rather than treating the gap as done.
                        warnings.Add($"{season}: read '{sheet.Title}' but found no usable SBV rows — will retry next sync.");
                    }
                    else
                    {
                        var sbvRows = snapshots.Select(s => new SbvRow(
                            s.RscId, s.PlayerName, (int?)s.PriorTier, s.Sbv, s.GamesPlayed, s.Rpv)).ToList();

                        // The same preseason-copy problem the stats below have: until the league
                        // rebuilds the sheet, a new season's SBV tab is last season's numbers
                        // under this season's name. Storing it means every player shows an SBV
                        // they have not earned yet — the true value before a ball is kicked is
                        // zero — and that number drives roster and trade decisions.
                        var gamesPrint = SbvRepository.GamesFingerprint(sbvRows);
                        var sbvTwin = sbvGamesFingerprints
                            .FirstOrDefault(kv => kv.Key != season && kv.Value == gamesPrint).Key;

                        var thisNum = SbvRepository.SeasonNumber(season) ?? int.MaxValue;
                        var twinNum = sbvTwin is null
                            ? int.MaxValue
                            : SbvRepository.SeasonNumber(sbvTwin) ?? int.MaxValue;

                        if (sbvTwin is not null && thisNum > twinNum)
                        {
                            // The games belong to the season actually played, which is the older
                            // label. Delete rather than merely skip: an earlier sync stored this
                            // copy before the check existed, and leaving it would keep serving
                            // last season's SBV as this season's.
                            SbvRepository.DeleteSeason(connection, season);
                            sbvGamesFingerprints.Remove(season);
                            warnings.Add(
                                $"{season}: SBV is last season's — same players and the same games "
                                + $"played as {sbvTwin}, so the sheet has not been rebuilt yet. "
                                + $"Not stored as {season}; SBV is 0 until games are played.");
                        }
                        else
                        {
                            if (sbvTwin is not null)
                            {
                                // Arrived newest-first, so the copy may already be stored under
                                // the newer label; the played season takes the numbers.
                                SbvRepository.DeleteSeason(connection, sbvTwin);
                                sbvGamesFingerprints.Remove(sbvTwin);
                                warnings.Add($"{sbvTwin}: SBV is identical to {season} — treated as a "
                                    + $"preseason copy of it, so only {season} is counted.");
                            }

                            using var tx = connection.BeginTransaction();
                            SbvRepository.ReplaceForSeason(connection, tx, season, sbvRows, syncedAt);
                            tx.Commit();
                            sbvGamesFingerprints[season] = gamesPrint;
                            loaded.Add((season, snapshots.Count));
                        }
                    }
                }

                if (NeedsStats(season))
                {
                    var (parsed, sw) = PlayerStatsMapper.Parse(grid);
                    warnings.AddRange(sw.Select(x => $"{season}: {x}"));

                    var statRows = parsed.Select(s => new StatRow(
                        s.RscId, s.PlayerName, (int)s.Tier, s.Team,
                        s.GamesPlayed, s.Wins, s.Losses, s.WinPct, s.Mvps,
                        s.Score, s.Goals, s.Assists, s.Saves, s.Shots, s.ShootingPct,
                        s.ScorePg, s.GoalsPg, s.AssistsPg, s.SavesPg, s.ShotsPg,
                        s.Cycles, s.HatTricks, s.Playmakers, s.Saviors,
                        s.DemosInflicted, s.DemosTaken)).ToList();

                    if (statRows.Count > 0)
                    {
                        // A preseason sheet is often last season's numbers under this season's
                        // name. Keeping both would double-weight them in a median and flatten
                        // every career trend, so it's reported instead of stored.
                        var fingerprint = PlayerStatsRepository.Fingerprint(statRows);
                        var twin = statFingerprints.FirstOrDefault(
                            kv => kv.Key != season && kv.Value == fingerprint).Key;

                        if (twin is not null)
                        {
                            // The numbers belong to whichever season was actually PLAYED, so
                            // the older label wins. Seasons arrive newest-first, so the twin
                            // already stored may be the preseason copy and has to give way.
                            var twinNum = SbvRepository.SeasonNumber(twin) ?? int.MaxValue;
                            var thisNum = SbvRepository.SeasonNumber(season) ?? int.MaxValue;

                            if (thisNum < twinNum)
                            {
                                PlayerStatsRepository.DeleteSeason(connection, twin);
                                statFingerprints.Remove(twin);
                                warnings.Add($"{twin}: stats are identical to {season} — treated as a "
                                    + $"preseason copy of it, so only {season} is counted.");

                                using var tx = connection.BeginTransaction();
                                PlayerStatsRepository.ReplaceForSeason(connection, tx, season, statRows, syncedAt);
                                tx.Commit();
                                statFingerprints[season] = fingerprint;
                                statSeasons++;
                            }
                            else
                            {
                                warnings.Add($"{season}: stats are identical to {twin} — looks like a "
                                    + $"preseason copy, so {season} is not counted as its own season.");
                            }
                        }
                        else
                        {
                            using var tx = connection.BeginTransaction();
                            PlayerStatsRepository.ReplaceForSeason(connection, tx, season, statRows, syncedAt);
                            tx.Commit();
                            statFingerprints[season] = fingerprint;
                            statSeasons++;
                        }
                    }
                }
            }

            // Everything now in the database, not just what this run fetched.
            var allSeasons = SbvRepository.LoadedSeasons(connection);
            if (allSeasons.Count == 0)
            {
                warnings.Add("No SBV season sheets could be read — SBV and prior tier will be blank.");
                return;
            }
            // The newest season held, for display ("SBV from S26 and earlier").
            sbvSeason = allSeasons.First();
            SettingsRepository.Set(connection, "sbv_season", sbvSeason);
            SettingsRepository.Set(connection, "sbv_seasons_loaded", string.Join(",", allSeasons));

            var statsHeld = PlayerStatsRepository.LoadedSeasons(connection).Count;

            var sbvPart = loaded.Count == 0
                ? $"SBV: all {allSeasons.Count} seasons already stored"
                : reused > 0
                    ? $"SBV: {string.Join(", ", loaded.Select(l => l.Season))} pulled, {reused} earlier season(s) already stored"
                    : $"SBV: {loaded.Count} season(s) pulled";

            var statsPart = statSeasons > 0
                ? $"stats: {statSeasons} season(s) pulled, {statsHeld} held"
                : $"stats: {statsHeld} season(s) held";

            sbvNote = $"{sbvPart}; {statsPart}";
        });

        // Demos and the accolade counts, layered onto seasons the SPV sheets already loaded.
        // Runs after the season step for that reason: there has to be a row to update.
        await TrySync("RPV extras", async () =>
        {
            if (folderClient is null || string.IsNullOrWhiteSpace(options.RpvFolderId))
            {
                rpvNote = "extras: no RPV folder configured";
                warnings.Add("No RPV folder configured — demos and accolades (cycles, hat tricks, "
                    + "playmakers, saviors) will stay blank. Set the RPV group folder in Settings.");
                return;
            }

            List<FolderSheet> sheets;
            try
            {
                sheets = [.. await folderClient.ListSiblingSpreadsheetsAsync(options.RpvFolderId!, ct)];
            }
            catch (Exception ex)
            {
                warnings.Add($"Could not list the RPV folder ({ex.Message}) — demos and accolades skipped.");
                return;
            }

            var stored = PlayerStatsRepository.SeasonsWithExtras(connection)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var storedRatings = PlayerStatsRepository.SeasonsWithRatings(connection)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var loaded = new List<string>();
            var ratingsLoaded = new List<string>();
            var skipped = 0;

            // Each season's MMR, for the career trend. A finished season is read once. The
            // newest is read every time: its MMR is still moving.
            var storedMmr = PlayerStatsRepository.SeasonsWithMmr(connection)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            static int SeasonNumber(string? s) => int.TryParse(new string((s ?? "").Where(char.IsDigit).ToArray()), out var n) ? n : 0;
            var newestSeason = sheets
                .Where(s => !SbvSheetMapper.IsExcludedTitle(s.Title))
                .Select(s => SbvSheetMapper.SeasonFromTitle(s.Title))
                .Where(s => s is not null)
                .OrderByDescending(SeasonNumber).FirstOrDefault();
            var mmrLoaded = new List<string>();

            foreach (var sheet in sheets)
            {
                if (SbvSheetMapper.IsExcludedTitle(sheet.Title)) continue;
                var season = SbvSheetMapper.SeasonFromTitle(sheet.Title);
                if (season is null) continue;

                if (!storedMmr.Contains(season) || string.Equals(season, newestSeason, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var mmrGrid = await sheetsClient.GetValuesAsync(sheet.SpreadsheetId, options.RpvContractsRange, ct);
                        var (mmrRows, mw) = SeasonMmrMapper.Parse(mmrGrid);
                        warnings.AddRange(mw.Select(x => $"{season} MMR: {x}"));
                        if (mmrRows.Count > 0)
                        {
                            using var mmrTx = connection.BeginTransaction();
                            PlayerStatsRepository.ApplySeasonMmr(connection, mmrTx, season,
                                mmrRows.Select(r => (r.RscId, r.Mmr)), syncedAt);
                            mmrTx.Commit();
                            if (!storedMmr.Contains(season)) mmrLoaded.Add($"{season} ({mmrRows.Count})");
                        }
                    }
                    catch
                    {
                        // Sheets before S17 have no such tab. Those seasons simply have no MMR.
                    }
                }

                // IDR and RPV live on another tab of the same sheet. Read once per season, like
                // the demos: a season that already has them is left alone.
                if (!storedRatings.Contains(season))
                {
                    try
                    {
                        var ratingGrid = await sheetsClient.GetValuesAsync(sheet.SpreadsheetId, options.RpvAggregateRange, ct);
                        var (ratings, rw) = RpvAggregateMapper.Parse(ratingGrid);
                        warnings.AddRange(rw.Select(x => $"{season} IDR/RPV: {x}"));
                        if (ratings.Count > 0)
                        {
                            using var ratingTx = connection.BeginTransaction();
                            var rated = PlayerStatsRepository.ApplyRatings(connection, ratingTx, season,
                                ratings.Select(r => (r.RscId, (int)r.Tier, r.Idr, r.Rpv, r.Sbv)));
                            ratingTx.Commit();
                            if (rated > 0) ratingsLoaded.Add($"{season} ({rated})");
                        }
                    }
                    catch
                    {
                        // Older sheets have no such tab. That season simply has no IDR or RPV.
                    }
                }

                // A finished season's demos never change, so this is a one-time read per season.
                if (stored.Contains(season)) { skipped++; continue; }

                IReadOnlyList<IReadOnlyList<string>> grid = [];
                foreach (var tab in options.RpvStatsRanges)
                {
                    try { grid = await sheetsClient.GetValuesAsync(sheet.SpreadsheetId, tab, ct); break; }
                    catch { /* renamed on this generation — try the next spelling */ }
                }
                if (grid.Count < 2) continue;

                var (parsed, w) = PlayerStatsMapper.Parse(grid);
                warnings.AddRange(w.Select(x => $"{season} RPV: {x}"));
                if (parsed.Count == 0) continue;

                var extras = parsed.Select(s => new StatRow(
                    s.RscId, s.PlayerName, (int)s.Tier, s.Team,
                    s.GamesPlayed, s.Wins, s.Losses, s.WinPct, s.Mvps,
                    s.Score, s.Goals, s.Assists, s.Saves, s.Shots, s.ShootingPct,
                    s.ScorePg, s.GoalsPg, s.AssistsPg, s.SavesPg, s.ShotsPg,
                    s.Cycles, s.HatTricks, s.Playmakers, s.Saviors,
                    s.DemosInflicted, s.DemosTaken)).ToList();

                using var tx = connection.BeginTransaction();
                var updated = PlayerStatsRepository.ApplyExtras(connection, tx, season, extras);
                tx.Commit();

                if (updated == 0)
                    warnings.Add($"{season} RPV: read {extras.Count} rows but none matched a stored "
                        + "season row — that season's stats may not be loaded yet.");
                else
                    loaded.Add($"{season} ({updated})");
            }

            rpvNote = loaded.Count > 0
                ? $"extras: {string.Join(", ", loaded)}" + (skipped > 0 ? $"; {skipped} already held" : "")
                : $"extras: nothing new ({skipped} season(s) already held)";
            if (ratingsLoaded.Count > 0) rpvNote += $"; IDR/RPV: {string.Join(", ", ratingsLoaded)}";
            if (mmrLoaded.Count > 0) rpvNote += $"; season MMR: {string.Join(", ", mmrLoaded)}";
        });

        await TrySync("Standings", async () =>
        {
            if (seasonSheets.Count == 0)
            {
                standingsNote = "no season sheets were discovered — standings skipped";
                return;
            }

            var storedStandings = StandingsRepository.LoadedStandingsSeasons(connection)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Same rule the SBV step follows: a finished season's record never changes, so only
            // genuinely new seasons and the newest sheet are opened.
            var toRead = seasonSheets
                .Where(c => c.Season == newestSeason || !storedStandings.Contains(c.Season))
                .OrderByDescending(c => SbvRepository.SeasonNumber(c.Season) ?? -1)
                .ToList();

            var written = 0;
            var unchanged = 0;
            // Seasons whose sheet turned out to be a preseason copy. Their game log is last
            // season's too, so building a schedule from it would invent fixtures nobody played.
            var preseasonCopies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (sheet, season) in toRead)
            {
                IReadOnlyList<IReadOnlyList<string>> grid;
                try
                {
                    grid = await sheetsClient.GetValuesAsync(sheet.SpreadsheetId, options.TeamStatsRange, ct);
                }
                catch (Exception ex)
                {
                    warnings.Add($"{season}: could not read '{options.TeamStatsRange}' ({ex.Message}) — standings skipped.");
                    continue;
                }
                if (grid.Count == 0) continue;

                var (parsed, w) = TeamStandingsMapper.Parse(grid);
                warnings.AddRange(w.Select(x => $"{season}: {x}"));
                if (parsed.Count == 0) continue;

                var rows = parsed.Select(r => new StandingRow(
                    r.Team, (int?)r.Tier, r.TierText, r.Franchise, r.Conference, r.Division,
                    r.GamesPlayed, r.Wins, r.Losses, r.WinPct, r.Pwe,
                    r.Sbv, r.TeamScore, r.Points,
                    r.Goals, r.Assists, r.Saves, r.Shots, r.ShootingPct,
                    r.GoalsAgainst, r.ShotsAgainst)).ToList();

                // The difference check: an unchanged season is left exactly as it is, so a sync
                // between match days does no writes at all.
                var key = $"standings_fp_{season}";
                var fingerprint = StandingsRepository.StandingsFingerprint(rows);
                if (SettingsRepository.Get(connection, key) == fingerprint) { unchanged++; continue; }

                // A new season's sheet begins as a copy of the finished one before it, holding
                // last season's results under this season's name until real games are played.
                // Stored as-is that fabricates a completed season, so the results are attributed
                // to whichever season was actually PLAYED — the older label always wins.
                var twin = StandingsRepository.StoredStandingsFingerprints(connection)
                    .FirstOrDefault(kv => !kv.Key.Equals(season, StringComparison.OrdinalIgnoreCase)
                                          && kv.Value == fingerprint).Key;

                if (twin is not null)
                {
                    var twinNum = SbvRepository.SeasonNumber(twin) ?? int.MaxValue;
                    var thisNum = SbvRepository.SeasonNumber(season) ?? int.MaxValue;

                    if (thisNum > twinNum)
                    {
                        warnings.Add($"{season}: standings are identical to {twin} — that sheet is still a "
                            + $"preseason copy, so {season} is not counted as a played season yet.");
                        preseasonCopies.Add(season);
                        continue;
                    }

                    // Seasons arrive newest-first, so the copy may already be stored under the
                    // later label. Drop it and keep the season that was actually played.
                    StandingsRepository.DeleteStandingsSeason(connection, twin);
                    warnings.Add($"{twin}: standings were identical to {season} — treated as a preseason "
                        + $"copy of it, so only {season} is counted.");
                }

                using (var tx = connection.BeginTransaction())
                {
                    StandingsRepository.ReplaceStandingsForSeason(connection, tx, season, rows, syncedAt);
                    tx.Commit();
                }
                SettingsRepository.Set(connection, key, fingerprint);
                written++;
            }

            // Schedule is the newest season only: the game log runs to tens of thousands of rows,
            // and older sheets record no opponent or match number to build fixtures from anyway.
            var schedulePart = "";
            var newestSheet = seasonSheets.FirstOrDefault(c => c.Season == newestSeason);

            // Whether the newest season SURVIVED as a played season, judged from what is
            // actually stored rather than from how it got there. A copy can be rejected
            // outright, or stored first and deleted later once an older season reveals it as
            // the twin — and only the end state distinguishes "played" from "not played yet".
            // Tracking the path missed the second case and wrote a schedule for a season whose
            // standings had just been removed.
            var newestWasPlayed = newestSeason is not null
                && connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM standings WHERE season = @newestSeason;",
                    new { newestSeason }) > 0;

            if (newestSeason is not null && !newestWasPlayed)
                // Its results are last season's, so its game log is too.
                StandingsRepository.DeleteStandingsSeason(connection, newestSeason);

            // The schedule belongs to the newest season actually PLAYED, which is not always
            // the newest SHEET: during preseason the latest sheet is still a copy. Reading only
            // the newest sheet in that state leaves the schedule empty altogether, when last
            // season's real game log was sitting right there.
            var scheduleSeason = connection.ExecuteScalar<string?>(
                "SELECT season FROM standings ORDER BY season_num DESC LIMIT 1;");
            var scheduleSheet = seasonSheets.FirstOrDefault(c => c.Season == scheduleSeason);

            if (scheduleSeason is null || scheduleSheet.Sheet is null)
            {
                schedulePart = "; schedule: no played season to read";
            }
            else
            {
                IReadOnlyList<IReadOnlyList<string>> log = [];
                foreach (var tab in options.GameLogRanges)
                {
                    try { log = await sheetsClient.GetValuesAsync(scheduleSheet.Sheet.SpreadsheetId, tab, ct); break; }
                    catch { /* tab absent on this generation of sheet — try the next spelling */ }
                }

                if (log.Count == 0)
                {
                    schedulePart = $"; schedule: no game log on {scheduleSeason}'s sheet";
                }
                else
                {
                    var (matches, mw) = ScheduleMapper.Parse(log);
                    warnings.AddRange(mw.Select(x => $"{scheduleSeason}: {x}"));

                    if (matches.Count == 0)
                    {
                        schedulePart = $"; schedule: {scheduleSeason}'s game log has no match numbers — skipped";
                    }
                    else
                    {
                        var mrows = matches.Select(m => new MatchRow(
                            (int?)m.Tier, m.TierText, m.MatchNumber, m.Team, m.Opponent,
                            m.Games, m.Wins, m.Losses, m.GoalsFor, m.GoalsAgainst)).ToList();

                        var mkey = $"schedule_fp_{scheduleSeason}";
                        var mfp = StandingsRepository.ScheduleFingerprint(mrows);
                        if (SettingsRepository.Get(connection, mkey) == mfp)
                        {
                            schedulePart = $"; schedule: {scheduleSeason} unchanged";
                        }
                        else
                        {
                            using var tx = connection.BeginTransaction();
                            StandingsRepository.ReplaceScheduleForSeason(connection, tx, scheduleSeason, mrows, syncedAt);
                            tx.Commit();
                            SettingsRepository.Set(connection, mkey, mfp);
                            schedulePart = $"; schedule: {scheduleSeason}, {mrows.Count} team-matches";
                        }
                    }
                }
            }

            var held = StandingsRepository.LoadedStandingsSeasons(connection).Count;
            standingsNote = written > 0
                ? $"standings: {written} season(s) updated, {held} held{schedulePart}"
                : $"standings: no changes ({unchanged} checked, {held} held){schedulePart}";
        });

        // The published fixture list: who plays whom, and when. Separate from the game log above,
        // which only knows about matches already played.
        await TrySync("Season Schedule", async () =>
        {
            if (string.IsNullOrWhiteSpace(options.ScheduleSpreadsheetId))
            {
                fixturesNote = "schedule: no sheet configured";
                return;
            }

            // Every tab is tried. Which ones are tier schedules is decided by what they contain,
            // not by a list here — the league has added a tier before and will again.
            var tabs = await sheetsClient.GetTabNamesAsync(options.ScheduleSpreadsheetId, ct);
            var rows = new List<FixtureRow>();
            var tiersRead = new List<string>();

            foreach (var tab in tabs)
            {
                IReadOnlyList<IReadOnlyList<string>> grid;
                try { grid = await sheetsClient.GetValuesAsync(options.ScheduleSpreadsheetId, $"'{tab}'!A1:AZ200", ct); }
                catch (Exception ex)
                {
                    warnings.Add($"schedule: could not read tab \"{tab}\" — {ex.Message}");
                    continue;
                }

                var (fixtures, tabWarnings) = SeasonScheduleMapper.Parse(tab, grid);
                warnings.AddRange(tabWarnings);
                if (fixtures.Count == 0) continue;

                tiersRead.Add(tab);
                rows.AddRange(fixtures.Select(f => new FixtureRow
                {
                    Tier = f.Tier,
                    TierNum = f.TierNum,
                    Conference = f.Conference,
                    MatchDay = f.MatchDay,
                    MatchDayNum = f.MatchDayNum,
                    IsPreseason = f.IsPreseason,
                    PlayedOn = f.PlayedOn?.ToString("yyyy-MM-dd"),
                    Team = f.Team,
                    Opponent = f.Opponent
                }));
            }

            if (rows.Count == 0)
            {
                // Loud rather than silent: a configured sheet that yields nothing means the ID is
                // wrong or the layout changed, and an empty schedule looks identical to "no games
                // scheduled yet".
                fixturesNote = "schedule: sheet read but no fixtures found";
                warnings.Add(
                    "schedule: the configured sheet produced no fixtures — check the ID in Settings, "
                    + "or the sheet's layout may have changed.");
                return;
            }

            var key = $"fixtures_fp_{season}";
            var fingerprint = SeasonFixtureRepository.Fingerprint(rows);
            if (SettingsRepository.Get(connection, key) == fingerprint)
            {
                fixturesNote = $"schedule: unchanged ({rows.Count} fixtures, {tiersRead.Count} tiers)";
                return;
            }

            using var tx = connection.BeginTransaction();
            SeasonFixtureRepository.ReplaceSeason(connection, tx, season, rows, syncedAt);
            tx.Commit();
            SettingsRepository.Set(connection, key, fingerprint);

            fixturesNote = $"schedule: {rows.Count} fixtures across {tiersRead.Count} tiers";
        });

        RecordSyncRun(connection, tabsSynced, errors, syncedAt);
        return new SyncRunResult(
            tabsSynced, warnings, errors, sbvSeason, sbvNote, futuresNote, standingsNote, rpvNote,
            fixturesNote, resolvedSeason);
    }

    private static void RecordSyncRun(SqliteConnection connection, IReadOnlyList<string> tabsSynced, IReadOnlyList<string> errors, string startedAt)
    {
        var status = errors.Count == 0 ? "succeeded" : tabsSynced.Count > 0 ? "partial" : "failed";
        connection.Execute(
            """
            INSERT INTO sync_runs (started_at, finished_at, status, error_message, tabs_synced)
            VALUES (@startedAt, @finishedAt, @status, @errorMessage, @tabsSynced);
            """,
            new
            {
                startedAt,
                finishedAt = DateTime.UtcNow.ToString("O"),
                status,
                errorMessage = errors.Count > 0 ? string.Join(" | ", errors) : null,
                tabsSynced = string.Join(",", tabsSynced)
            });
    }
}
