using GMHub.Sync;
using GMHub.Sync.Auth;
using Microsoft.Data.Sqlite;

if (args.Length >= 1 && args[0] == "--db")
{
    // dotnet run -- --db <connectionString>
    using var connection = new SqliteConnection(args[1]);
    connection.Open();

    void Report(string label, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        Console.WriteLine($"=== {label} ===");
        while (reader.Read())
        {
            var values = Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetValue(i)?.ToString() ?? "NULL");
            Console.WriteLine("  " + string.Join(" | ", values));
        }
    }

    Report("app_settings", "SELECT key, value FROM app_settings;");
    Report("franchise count", "SELECT COUNT(*) FROM franchises;");
    Report("franchises with a GM (from Franchises tab)",
        "SELECT franchise_name, gm_display_name, prefix FROM franchises WHERE gm_display_name IS NOT NULL AND franchise_name <> gm_display_name ORDER BY franchise_name LIMIT 10;");
    Report("fallback rows (franchise_name == gm name)",
        "SELECT COUNT(*) FROM franchises WHERE franchise_name = gm_display_name;");
    Report("rows with no GM at all",
        "SELECT COUNT(*) FROM franchises WHERE gm_display_name IS NULL;");
    Report("sample resolved pick owners",
        "SELECT f.franchise_name, f.gm_display_name, COUNT(*) AS picks FROM draft_picks dp " +
        "JOIN franchises f ON f.franchise_id = dp.owning_franchise_id GROUP BY f.franchise_id ORDER BY picks DESC LIMIT 5;");
    Report("draft_picks count", "SELECT COUNT(*) FROM draft_picks;");
    Report("teams count", "SELECT COUNT(*) FROM teams;");
    Report("team_caps count", "SELECT COUNT(*) FROM team_caps;");
    Report("my franchise's rosters (current)",
        "SELECT t2.name AS tier, p.display_name, re.mmr, 'keeperRd=' || COALESCE(re.keeper_round, 'none') AS keeper, re.sbv FROM roster_entries re " +
        "JOIN players p ON p.player_id = re.player_id " +
        "JOIN teams t ON t.team_id = re.team_id " +
        "JOIN tiers t2 ON t2.tier_id = t.tier_id " +
        "JOIN franchises f ON f.franchise_id = t.franchise_id " +
        "WHERE f.franchise_name = (SELECT value FROM app_settings WHERE key='own_franchise_name') " +
        "AND re.is_watchlist = 0 ORDER BY t2.rank_order, re.mmr DESC;");
    Report("my franchise's caps",
        "SELECT t2.name AS tier, tc.cap, tc.remaining_mmr FROM team_caps tc " +
        "JOIN teams t ON t.team_id = tc.team_id JOIN tiers t2 ON t2.tier_id = t.tier_id " +
        "JOIN franchises f ON f.franchise_id = t.franchise_id " +
        "WHERE f.franchise_name = (SELECT value FROM app_settings WHERE key='own_franchise_name') " +
        "ORDER BY t2.rank_order;");
    Report("watchlist count", "SELECT COUNT(*) FROM roster_entries WHERE is_watchlist = 1;");
    Report("sbv rows per season (top 6)",
        "SELECT season, COUNT(*) FROM sbv_snapshots GROUP BY season ORDER BY season_num DESC LIMIT 6;");
    Report("total sbv rows", "SELECT COUNT(*) FROM sbv_snapshots;");
    Report("my players resolving to a season OLDER than the newest (the fallback at work)",
        "WITH latest AS (SELECT rsc_id, season, season_num, sbv, prior_tier_id, " +
        "  ROW_NUMBER() OVER (PARTITION BY rsc_id ORDER BY season_num DESC) rn " +
        "  FROM sbv_snapshots WHERE sbv IS NOT NULL OR prior_tier_id IS NOT NULL) " +
        "SELECT pp.player_name, l.season, l.sbv, t.name FROM player_pool pp " +
        "JOIN latest l ON l.rsc_id = pp.rsc_id AND l.rn = 1 " +
        "LEFT JOIN tiers t ON t.tier_id = l.prior_tier_id " +
        "WHERE pp.franchise_name = (SELECT value FROM app_settings WHERE key='own_franchise_name') " +
        "  AND l.season <> (SELECT value FROM app_settings WHERE key='sbv_season') " +
        "ORDER BY l.season_num DESC LIMIT 10;");
    Report("my players with NO sbv in any season",
        "SELECT COUNT(*) FROM player_pool pp WHERE pp.franchise_name = (SELECT value FROM app_settings WHERE key='own_franchise_name') " +
        "AND NOT EXISTS (SELECT 1 FROM sbv_snapshots s WHERE s.rsc_id = pp.rsc_id AND s.sbv IS NOT NULL);");
    Report("draft picks: current vs future",
        "SELECT is_future, COUNT(*) FROM draft_picks GROUP BY is_future;");
    Report("my picks by tier and round",
        "SELECT t.name, dp.round, COUNT(*), COALESCE(GROUP_CONCAT(dp.keeper_note, ', '), '') FROM draft_picks dp " +
        "JOIN franchises f ON f.franchise_id = dp.owning_franchise_id JOIN tiers t ON t.tier_id = dp.tier_id " +
        "WHERE f.franchise_name = (SELECT value FROM app_settings WHERE key='own_franchise_name') AND dp.is_future = 0 " +
        "GROUP BY t.rank_order, dp.round ORDER BY t.rank_order, dp.round;");
    Report("KEEPER CHECK: my players' keeper rounds vs picks I hold in that tier",
        "SELECT t.name AS tier, pp.player_name, pp.keeper_round, " +
        "  CASE WHEN EXISTS (SELECT 1 FROM draft_picks dp JOIN franchises f2 ON f2.franchise_id = dp.owning_franchise_id " +
        "    WHERE f2.franchise_name = pp.franchise_name AND dp.tier_id = pp.tier_id AND dp.round = pp.keeper_round AND dp.is_future = 0) " +
        "  THEN 'HAVE the pick' ELSE 'missing' END AS verdict " +
        "FROM player_pool pp JOIN tiers t ON t.tier_id = pp.tier_id " +
        "WHERE pp.franchise_name = (SELECT value FROM app_settings WHERE key='own_franchise_name') AND pp.keeper_round IS NOT NULL " +
        "ORDER BY t.rank_order, pp.keeper_round;");
    Report("last sync_run", "SELECT status, tabs_synced, error_message FROM sync_runs ORDER BY sync_run_id DESC LIMIT 1;");
    return 0;
}

if (args.Length >= 5 && args[0] == "--dump")
{
    // dotnet run -- --dump <keyPath> <spreadsheetId> <range> <outFile>
    var dsv = ServiceAccountCredentialProvider.CreateSheetsService(args[1]);
    var dcl = new GoogleSheetsClient(dsv);
    var rows = await dcl.GetValuesAsync(args[2], args[3]);
    // Escape newlines inside cells, or a multi-line cell silently splits into extra rows
    // and every column after it looks shifted.
    await File.WriteAllLinesAsync(args[4], rows.Select(r =>
        string.Join("\t", r.Select(c => c.Replace("\r", "").Replace("\n", "\\n")))));
    Console.WriteLine($"wrote {rows.Count} rows to {args[4]}");
    return 0;
}

if (args.Length >= 3 && args[0] == "--tabs")
{
    // dotnet run -- --tabs <keyPath> <spreadsheetId>
    var tsvc = ServiceAccountCredentialProvider.CreateSheetsService(args[1]);
    var meta = await tsvc.Spreadsheets.Get(args[2]).ExecuteAsync();
    Console.WriteLine($"'{meta.Properties.Title}' has {meta.Sheets.Count} tab(s):");
    foreach (var s in meta.Sheets)
        Console.WriteLine($"  gid={s.Properties.SheetId,-12} {s.Properties.Title}  ({s.Properties.GridProperties?.RowCount}x{s.Properties.GridProperties?.ColumnCount})");
    return 0;
}

if (args.Length >= 3 && args[0] == "--sql")
{
    // dotnet run -- --sql <connectionString> "<query>"
    using var q = new SqliteConnection(args[1]);
    q.Open();
    using var cmd = q.CreateCommand();
    cmd.CommandText = args[2];
    using var rd = cmd.ExecuteReader();
    Console.WriteLine(string.Join(" | ", Enumerable.Range(0, rd.FieldCount).Select(rd.GetName)));
    while (rd.Read())
        Console.WriteLine(string.Join(" | ", Enumerable.Range(0, rd.FieldCount).Select(i => rd.GetValue(i)?.ToString() ?? "NULL")));
    return 0;
}

if (args.Length >= 4 && args[0] == "--grep")
{
    // dotnet run -- --grep <keyPath> <spreadsheetId> <range> <needle>
    var gsvc = ServiceAccountCredentialProvider.CreateSheetsService(args[1]);
    var gclient = new GoogleSheetsClient(gsvc);
    var rows = await gclient.GetValuesAsync(args[2], args[3]);
    var needle = args.Length > 4 ? args[4] : "";
    Console.WriteLine($"header: {string.Join(" | ", rows.FirstOrDefault() ?? [])}");
    var hits = 0;
    for (var i = 1; i < rows.Count; i++)
    {
        if (rows[i].Any(c => c.Contains(needle, StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"row {i + 1}: {string.Join(" | ", rows[i])}");
            if (++hits >= 20) break;
        }
    }
    if (hits == 0) Console.WriteLine($"no rows containing '{needle}'");
    return 0;
}

if (args.Length >= 3 && args[0] == "--folder")
{
    // dotnet run -- --folder <keyPath> <spreadsheetId>
    var dsvc = ServiceAccountCredentialProvider.CreateDriveService(args[1]);
    var get = dsvc.Files.Get(args[2]);
    get.Fields = "id, name, parents";
    get.SupportsAllDrives = true;
    var meta = await get.ExecuteAsync();
    Console.WriteLine($"sheet: {meta.Name}");
    Console.WriteLine($"parents visible: {(meta.Parents is null || meta.Parents.Count == 0 ? "NONE (shared directly, not via a folder)" : string.Join(", ", meta.Parents))}");

    var fc = new GoogleDriveFolderClient(dsvc);
    var siblings = await fc.ListSiblingSpreadsheetsAsync(args[2]);
    Console.WriteLine($"sibling spreadsheets found: {siblings.Count}");
    foreach (var s in siblings) Console.WriteLine($"  {s.SpreadsheetId}  {s.Title}");
    return 0;
}

if (args.Length >= 3 && args[0] == "--standings")
{
    // dotnet run -- --standings <keyPath> <spreadsheetId>
    var stsvc = ServiceAccountCredentialProvider.CreateSheetsService(args[1]);
    var stcl = new GoogleSheetsClient(stsvc);

    var tsGrid = await stcl.GetValuesAsync(args[2], "Team Stats");
    var (standings, sWarn) = GMHub.Sync.Mappers.TeamStandingsMapper.Parse(tsGrid);
    Console.WriteLine($"=== Team Stats: {tsGrid.Count} sheet rows -> {standings.Count} teams ===");
    foreach (var w in sWarn) Console.WriteLine("  ! " + w);
    foreach (var r in standings.OrderByDescending(r => r.WinPct ?? 0).Take(6))
        Console.WriteLine($"  {r.Tier,-9} {r.Team,-20} {r.Franchise,-18} {r.Wins,2}-{r.Losses,-2} "
            + $"wp={r.WinPct,6:P1} gf={r.Goals,4} ga={r.GoalsAgainst,4} conf={r.Conference} div={r.Division ?? "—"}");

    // The game log's tab name drifts between sheet generations, and the older layout has no
    // opponent or match number at all, so absence is a normal outcome rather than an error.
    IReadOnlyList<IReadOnlyList<string>> gdGrid = [];
    foreach (var tab in new[] { "game_Data", "Imported Game Data", "Game Data" })
    {
        try { gdGrid = await stcl.GetValuesAsync(args[2], tab); Console.WriteLine($"\n(game log tab: {tab})"); break; }
        catch { /* try the next spelling */ }
    }
    var (sched, cWarn) = GMHub.Sync.Mappers.ScheduleMapper.Parse(gdGrid);
    Console.WriteLine($"\n=== game_Data: {gdGrid.Count} sheet rows -> {sched.Count} team-matches ===");
    foreach (var w in cWarn) Console.WriteLine("  ! " + w);
    foreach (var r in sched.Take(6))
        Console.WriteLine($"  {r.TierText,-9} M{r.MatchNumber,-3} {r.Team,-20} vs {r.Opponent,-20} "
            + $"{r.Wins}-{r.Losses} ({r.Games}g) gf={r.GoalsFor} ga={r.GoalsAgainst}");

    // The real check: the two tabs are produced independently, so folding the game log has
    // to reproduce the standings table. Any drift means the fold is wrong.
    Console.WriteLine("\n=== cross-check: game_Data folded vs Team Stats ===");
    var folded = sched
        .GroupBy(r => (r.TierText, r.Team))
        .ToDictionary(g => g.Key, g => (
            W: g.Sum(x => x.Wins), L: g.Sum(x => x.Losses),
            GP: g.Sum(x => x.Games), GF: g.Sum(x => x.GoalsFor ?? 0)));

    int agree = 0, differ = 0, absent = 0;
    foreach (var s in standings)
    {
        var key = (s.TierText, s.Team);
        if (!folded.TryGetValue(key, out var f)) { absent++; continue; }
        var ok = f.W == (s.Wins ?? -1) && f.L == (s.Losses ?? -1) && f.GP == (s.GamesPlayed ?? -1);
        if (ok) agree++;
        else if (differ++ < 8)
            Console.WriteLine($"  DIFF {s.Tier,-9} {s.Team,-20} sheet {s.Wins}-{s.Losses}/{s.GamesPlayed}gp "
                + $"vs folded {f.W}-{f.L}/{f.GP}gp  (goals sheet {s.Goals} vs folded {f.GF})");
    }
    Console.WriteLine($"  agree={agree}  differ={differ}  no-game-data={absent}");
    return 0;
}

if (args.Length >= 2 && args[0] == "--rosterview")
{
    // dotnet run -- --rosterview <connectionString>
    using var rvConnection = new SqliteConnection(args[1]);
    rvConnection.Open();
    var view = GMHub.Data.Repositories.RosterViewRepository.Load(rvConnection);
    Console.WriteLine($"franchise: {view.FranchiseName} (gm: {view.GmName}) · SBV season: {view.SbvSeason ?? "none"}");
    Console.WriteLine($"tiers: {view.Tiers.Count}");
    foreach (var t in view.Tiers)
    {
        var used = t.Roster.Sum(p => p.Mmr ?? 0);
        Console.WriteLine($"  {t.Tier,-11} team={t.TeamName,-22} cap={t.Cap,7} used={used,7} roster={t.Roster.Count} shortlist={t.ShortlistCount}");
        foreach (var p in t.Roster)
            Console.WriteLine($"      {p.Name,-22} mmr={p.Mmr,6} sbv={p.Sbv,6} prior={p.PriorTier ?? "—",-11} {p.ContractStatus}");
    }
    return 0;
}

if (args.Length >= 3 && args[0] == "--setfranchise")
{
    // dotnet run -- --setfranchise <connectionString> <franchiseName>
    GMHub.Data.DbInitializer.Initialize(args[1]);
    using var settingsConnection = new SqliteConnection(args[1]);
    settingsConnection.Open();
    GMHub.Data.Repositories.SettingsRepository.Set(settingsConnection, "own_franchise_name", args[2]);
    Console.WriteLine($"own_franchise_name = {args[2]}");
    return 0;
}

if (args.Length >= 3 && args[0] == "--sync")
{
    // dotnet run -- --sync <keyPath> <connectionString>
    GMHub.Data.DbInitializer.Initialize(args[2]);
    var syncService = ServiceAccountCredentialProvider.CreateSheetsService(args[1]);
    var syncClient = new GoogleSheetsClient(syncService);
    var driveService = ServiceAccountCredentialProvider.CreateDriveService(args[1]);
    var folderClient = new GoogleDriveFolderClient(driveService);
    var options = new SyncOptions(
        ContractsSpreadsheetId: "15iErDBrEPsB9AqYroMHh7oDC9Uf5hg7_BcNT9BmHwgw",
        TierMakerSpreadsheetId: "1Z9ylVk_GeobDzik7kqeW2t81Z0Hg7wZdp0OrAlLnt_s",
        RpvSpreadsheetId: "1WnB3poDjQloV8pcyDlwCQMTbqspgHOBxHxXbO0LOo0k",
        DraftBoardSpreadsheetId: "1kJqeH1aDhLuMdFuXpwu6Fov8a1bP866om0AvwT4Kys0",
        Season: "S27")
    {
        SbvFolderId = "1LAMtIXBGxl5quNLRUi-JQSYK7N4TsTO6",
        // Demos and accolades live only on the RPV sheets, in their own folder.
        RpvFolderId = "1JtD3IdI0jqbKRxXOB1XPsw_c_FPSehky",
        // Next season's futures log — NOT the Draft Layout's Futures tab, which holds last
        // season's futures as they resolved into this draft.
        FuturesSpreadsheetId = "1XWIKNL1HjZspeU5wWGiqHMKJoMlB0Rg4rqc5xla1jQY",
        MembersSpreadsheetId = "135E24RWpTJqBdFqwoD4dOU0O_hb0KALtsv_gBVBYNlo",
        // Mirrors what the app reads from Settings.
        // Read from the database the app writes, so a CLI sync can't silently switch the
        // keeper source out from under it. --outdated / --current force it either way.
        TierMakerOutdated = args.Contains("--outdated") || (!args.Contains("--current") && ReadOutdatedFlag(args[2]))
    };

    var orchestrator = new SyncOrchestrator(syncClient, args[2], options, folderClient);
    var syncResult = await orchestrator.RunAsync();

    Console.WriteLine($"tabsSynced: {string.Join(", ", syncResult.TabsSynced)}");
    if (syncResult.FuturesNote is not null) Console.WriteLine($"  futures: {syncResult.FuturesNote}");
    if (syncResult.SbvNote is not null) Console.WriteLine($"  sbv: {syncResult.SbvNote}");
    if (syncResult.RpvNote is not null) Console.WriteLine($"  rpv: {syncResult.RpvNote}");
    if (syncResult.StandingsNote is not null) Console.WriteLine($"  standings: {syncResult.StandingsNote}");
    foreach (var w in syncResult.Warnings.Take(10)) Console.WriteLine($"  warning: {w}");
    if (syncResult.Warnings.Count > 10) Console.WriteLine($"  ... and {syncResult.Warnings.Count - 10} more warnings");
    foreach (var e in syncResult.Errors) Console.WriteLine($"  error: {e}");
    return 0;
}

// Verifies a service-account key can actually authenticate and read a given
// spreadsheet — usage: dotnet run -- <keyPath> <spreadsheetId> [range]
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: GMHub.SmokeTest <serviceAccountKeyPath> <spreadsheetId> [range]");
    Console.Error.WriteLine("   or: GMHub.SmokeTest --db <connectionString>");
    return 1;
}

var keyPath = args[0];
var spreadsheetId = args[1];
var range = args.Length > 2 ? args[2] : "A1:A1";

try
{
    var service = ServiceAccountCredentialProvider.CreateSheetsService(keyPath);
    var client = new GoogleSheetsClient(service);

    var metaRequest = service.Spreadsheets.Get(spreadsheetId);
    metaRequest.Fields = "properties.title,sheets.properties(title)";
    var meta = await metaRequest.ExecuteAsync();

    Console.WriteLine($"OK — spreadsheet title: {meta.Properties.Title}");
    Console.WriteLine($"OK — tab count: {meta.Sheets.Count}");
    Console.WriteLine("     tabs: " + string.Join(" | ", meta.Sheets.Select(s => s.Properties.Title)));

    var values = await client.GetValuesAsync(spreadsheetId, range);
    Console.WriteLine($"OK — read range '{range}': {values.Count} row(s)");
    foreach (var row in values.Take(3))
        Console.WriteLine("  " + string.Join(" | ", row));

    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAILED: {ex.GetType().Name}: {ex.Message}");
    return 1;
}

// Same default as the app: preseason assumes the Tier Maker is mid-rebuild, so a database
// that has never been told otherwise reads keeper rounds from Contracts · Count/Keeper.
static bool ReadOutdatedFlag(string connectionString)
{
    try
    {
        using var c = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_settings WHERE key = 'tiermaker_outdated';";
        var v = cmd.ExecuteScalar() as string;
        return v is null || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }
    catch
    {
        return true;
    }
}
