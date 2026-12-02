using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using GMHub.Sync;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

public class SyncOrchestratorTests
{
    private const string ContractsId = "contracts-sheet";
    private const string TierMakerId = "tiermaker-sheet";
    private const string RpvId = "rpv-sheet";
    private const string DraftId = "draft-sheet";
    private const string FuturesId = "futures-sheet";
    private const string MembersId = "members-sheet";

    // Real rows from each dataset's OWN sheet — no Franchise Hub involvement.
    private static readonly string[][] FranchisesGrid =
    [
        ["Franchise", "GM", "Prefix"],
        ["Art Club", "Irishhhh", "ART"],
        ["Buggin Out", "pythagorjags", "BUG"],
    ];

    private static readonly string[][] TeamsGrid =
    [
        ["Team", "Franchise", "Tier", "Tier Cap", "Used", "Cap Remaining"],
        ["Pixel Picassos", "Art Club", "Elite", "6005", "2985", "3020"],
        ["Mosaic Maestros", "Art Club", "Veteran", "5625", "1390", "4235"],
        ["Black Widows", "Buggin Out", "Elite", "6005", "5975", "30"],
    ];

    // The Tier Maker tab holds two blocks side by side: players (A–G, carrying the keeper
    // round) and the tier definition table (I–L). Column H is the empty separator.
    // "Mosaic Guy" below has Count=3 but Keeper=2 — the real sheet does this for players on
    // an MMR border, and the league enforces the KEEPER round, so the app must read that one.
    private static readonly string[][] TierMakerGrid =
    [
        ["RSC ID", "Player Name", "Base MMR", "Effective MMR", "Tier", "Count", "Keeper", "", "Tier", "Teams", "Min FA/Team", "Ideal Δ"],
        ["RSC005308", "6 lbs of Yeet", "1505", "1510", "Elite", "2", "2", "", "Legend", "8", "1.50", ""],
        ["RSC014097", "Dizz5625", "1480", "1480", "Elite", "6", "6", "", "Premier", "20", "1.50", ""],
        ["RSC009001", "Mosaic Guy", "1400", "1410", "Veteran", "3", "2", "", "Elite", "24", "1.50", ""],
        ["RSC088888", "Unsigned Prospect", "1100", "1100", "Prospect", "3", "3", "", "Veteran", "24", "1.50", ""],
    ];

    private static readonly string[][] ContractsGrid =
    [
        ["RSC ID", "Player Name", "Franchise", "Team", "Base MMR", "Current MMR", "Contract Status", "Contract Length", "Waiver End", "Tier", "Captain"],
        ["RSC005308", "6 lbs of Yeet", "Art Club", "Pixel Picassos", "1505", "1505", "Rostered", "1", "", "Elite", "FALSE"],
        ["RSC014097", "Dizz5625", "Art Club", "Pixel Picassos", "1480", "1480", "Rostered", "1", "", "Elite", "TRUE"],
        ["RSC009001", "Mosaic Guy", "Art Club", "Mosaic Maestros", "1400", "1410", "Rostered", "2", "", "Veteran", "FALSE"],
        ["RSC000777", "Free Agent Fred", "", "", "1200", "1200", "Perm FA in Waiting.", "0", "", "Rival", "FALSE"],
    ];

    // The Contracts sheet's own Tiers tab — team counts when the Tier Maker is skipped.
    private static readonly string[][] ContractsTiersGrid =
    [
        ["Tier", "Teams", "Min FA/Team", "Ideal Δ", "Max MMR", "Min MMR", "Δ", "T Max MMR"],
        ["Legend", "8", "1.50", "", "2040", "1800", "240", "2040"],
        ["Elite", "24", "1.50", "", "1550", "1420", "130", "1550"],
    ];

    // The Draft Board's own Picks tab: carries the owning franchise directly, plus a
    // "Keeper?" column marking picks already committed to a keeper.
    private static readonly string[][] PicksGrid =
    [
        ["Tier", "Round #", "Pick #", "Pck/Rd", "Pick Origin", "Pick Owner", "Franchise", "Keeper?"],
        ["Elite", "1", "1", "1", "Irishhhh", "Irishhhh", "Art Club", ""],
        ["Elite", "2", "25", "1", "Irishhhh", "Irishhhh", "Art Club", "6 lbs of Yeet"],
        ["Elite", "4", "73", "1", "pythagorjags", "Irishhhh", "Art Club", ""],
        ["Elite", "3", "49", "1", "Irishhhh", "pythagorjags", "Buggin Out", ""],
        // The tier table living to the right of the same tab must not become a pick.
        ["Legend", "", "", "", "", "", "", ""],
    ];

    // Next season's futures are a hand-typed transaction log, not an ownership table.
    // "Received" lands with GM (A); "Lost" lands with GM (B).
    private static readonly string[][] FuturesGrid =
    [
        ["Verified", "Date", "GM (A)", "Pick Received (Given by GM B)", "Pick Lost (Or Pick GM A giving to GM B)", "GM (B)"],
        ["TRUE", "8/17", "Irishhhh", "pythagorjags' S28 1st Round Elite", "", "pythagorjags"],
        ["TRUE", "8/18", "Irishhhh", "", "Irishhhh's S28 3rd round Veteran", "pythagorjags"],
        ["FALSE", "8/21", "Irishhhh", "pythagorjags' S28 5th Round Elite", "", "pythagorjags"],
    ];

    // The league's member registry. It lists every player who ever signed, so most rows
    // here are NOT in the current pool and must not be inserted into it.
    private static readonly string[][] MembersGrid =
    [
        ["RSC ID", "Player Name", "Discord ID", "3v3 Active/Returning"],
        ["RSC005308", "6 lbs of Yeet", "491861366001369109", "TRUE"],
        ["RSC009001", "Mosaic Guy", "205551234567890123", "TRUE"],
        ["RSC099999", "Long Retired", "111122223333444455", "FALSE"],
        // A stray note in the ID column would produce a broken Discord mention.
        ["RSC014097", "Dizz5625", "n/a", "TRUE"],
    ];

    // The season sheet's "Stats" tab — same spreadsheet as SBV, different tab.
    private static readonly string[][] StatsGrid =
    [
        ["Tier", "RSC ID", "Name", "Team", "GP", "W", "L", "Win%", "MVPs", "Pts", "Goals", "Assists",
         "Saves", "Shots", "Shot %", "PPG", "GPG", "APG", "SvPG", "ShPG", "Cycles", "Hat Tricks",
         "Playmakers", "Saviors", "DI", "DT"],
        ["Elite", "RSC005308", "6 lbs of Yeet", "Pixel Picassos", "46", "27", "19", "0.587", "8",
         "18730", "45", "24", "76", "122", "0.37", "407.17", "0.98", "0.52", "1.65", "2.65",
         "12", "4", "2", "12", "76", "37"],
        // The same player in a second tier the same season — the real sheet does this, and
        // keying on player+season alone would drop one of the two rows.
        ["Veteran", "RSC005308", "6 lbs of Yeet", "Mosaic Maestros", "5", "1", "4", "0.200", "0",
         "1234", "3", "1", "5", "5", "0.60", "246.80", "0.60", "0.20", "1.00", "1.00",
         "0", "0", "0", "1", "6", "5"],
    ];

    // The season sheet's "Player Stats" tab. One tab feeds two datasets — SBV and the full
    // stat line — so this fixture carries both, and uses the sheet's ABBREVIATED column names
    // ("P", "G", "A", "Sv", "Sh", "Sh%") rather than the RPV sheet's spelled-out ones, which
    // is the layout the mapper has to cope with in practice.
    private static readonly string[][] RpvGrid =
    [
        ["Tier", "RSC ID", "Player Name", "Team(s)", "Franchise(s)", "Conf.", "Div", "SBV", "TS", "GP",
         "W%", "W", "L", "MVPs", "P", "G", "A", "Sv", "Sh", "Sh%", "PPG", "GPG", "APG", "SvPG", "ShPG"],
        ["Veteran", "RSC005308", "6 lbs of Yeet", "Some Team", "Dwarf Haven", "Lunar", "N/A", "83.4", "900", "44",
         "0.500", "22", "22", "3", "9000", "20", "15", "40", "70", "0.29", "204.55", "0.45", "0.34", "0.91", "1.59"],
        ["Rival", "RSC014097", "Dizz5625", "Other Team", "Shell Corp", "Solar", "N/A", "65.3", "880", "50",
         "0.480", "24", "26", "2", "8800", "18", "12", "38", "65", "0.28", "176.00", "0.36", "0.24", "0.76", "1.30"],
        // The same player twice in one season, because he played in two tiers. The real sheets
        // do this, and keying stats on player+season alone would silently drop one row.
        // A dedicated subject: Mosaic Guy is used elsewhere to prove SBV falls back to an
        // older season, so giving him an S26 row here would quietly break that test.
        ["Elite", "RSC077777", "Two Tier Tim", "Pixel Picassos", "Art Club", "Lunar", "N/A", "70.1", "910", "46",
         "0.587", "27", "19", "8", "18730", "45", "24", "76", "122", "0.37", "407.17", "0.98", "0.52", "1.65", "2.65"],
        ["Veteran", "RSC077777", "Two Tier Tim", "Mosaic Maestros", "Art Club", "Lunar", "N/A", "70.1", "300", "5",
         "0.200", "1", "4", "0", "1234", "3", "1", "5", "5", "0.60", "246.80", "0.60", "0.20", "1.00", "1.00"],
    ];

    private static SyncOptions Options() => new(
        ContractsSpreadsheetId: ContractsId,
        TierMakerSpreadsheetId: TierMakerId,
        RpvSpreadsheetId: RpvId,
        DraftBoardSpreadsheetId: DraftId,
        Season: "S27")
    {
        FuturesSpreadsheetId = FuturesId,
        MembersSpreadsheetId = MembersId
    };

    private static FakeSheetsClient Client(SyncOptions o) => new FakeSheetsClient()
        .WithTitle(RpvId, "RSC S26 RPV")
        .With(ContractsId, o.FranchisesRange, FranchisesGrid)
        .With(ContractsId, o.TeamsRange, TeamsGrid)
        .With(TierMakerId, o.TierMakerRange, TierMakerGrid)
        .With(ContractsId, o.ContractsRange, ContractsGrid)
        .With(RpvId, o.SbvPlayerStatsRange, RpvGrid)
        .With(RpvId, o.RpvStatsRanges[0], StatsGrid)
        .With(DraftId, o.PicksRange, PicksGrid)
        .With(FuturesId, o.FuturesLogRange, FuturesGrid)
        .With(MembersId, o.MembersRange, MembersGrid);

    private static string NewTempDb()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gmhub_sync_{Guid.NewGuid():N}.db");
        DbInitializer.Initialize($"Data Source={path}");
        return path;
    }

    [Fact]
    public async Task RunAsync_SyncsEveryDatasetFromItsOwnSheet()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            var result = await new SyncOrchestrator(Client(options), cs, options).RunAsync();

            Assert.Empty(result.Errors);
            Assert.Equal(["Franchises", "Teams", "Contracts", "Discord IDs", "Tier Maker", "Draft picks", "Future picks", "SBV seasons", "RPV extras", "Standings", "Season Schedule"], result.TabsSynced);
            Assert.Equal(SyncOrchestrator.TotalSteps, result.TabsSynced.Count);

            using var db = new SqliteConnection(cs);
            db.Open();

            // Franchise <-> GM stay distinct identities.
            Assert.Equal("Irishhhh", db.QuerySingle<string>(
                "SELECT gm_display_name FROM franchises WHERE franchise_name = 'Art Club';"));

            // Keeper rounds come from the Tier Maker, not Contracts — this is the number a
            // pick must match to retain the player, so losing it would break keeper planning.
            Assert.Equal(2, db.ExecuteScalar<long>(
                "SELECT keeper_round FROM player_pool WHERE player_name = '6 lbs of Yeet';"));
            Assert.Equal(6, db.ExecuteScalar<long>(
                "SELECT keeper_round FROM player_pool WHERE player_name = 'Dizz5625';"));
            // Mosaic Guy is Count=3 / Keeper=2. The league enforces the Keeper round, so
            // reading Count here would understate the pick needed to retain him.
            Assert.Equal(2, db.ExecuteScalar<long>(
                "SELECT keeper_round FROM player_pool WHERE player_name = 'Mosaic Guy';"));
            Assert.Equal(1510.0, db.ExecuteScalar<double>(
                "SELECT effective_mmr FROM player_pool WHERE player_name = '6 lbs of Yeet';"));

            // A Tier Maker player absent from Contracts is still added, so search finds them.
            Assert.Equal(3, db.ExecuteScalar<long>(
                "SELECT keeper_round FROM player_pool WHERE player_name = 'Unsigned Prospect';"));

            // 4 from Contracts + 1 Tier-Maker-only player.
            Assert.Equal(5, db.ExecuteScalar<int>("SELECT COUNT(*) FROM player_pool;"));
            Assert.Null(db.QuerySingle<string?>(
                "SELECT franchise_name FROM player_pool WHERE player_name = 'Free Agent Fred';"));
            Assert.Equal(1, db.ExecuteScalar<int>(
                "SELECT is_captain FROM player_pool WHERE player_name = 'Dizz5625';"));

            // Tier defs carry team counts (pick valuation needs these) and caps (from Teams).
            var elite = db.QuerySingle<(long TeamCount, double Cap)>(
                "SELECT team_count, cap FROM tier_defs WHERE tier_id = 3;"); // Elite
            Assert.Equal(24, elite.TeamCount);
            Assert.Equal(6005.0, elite.Cap);

            // Legend has a definition even with no teams rostered yet.
            Assert.Equal(8, db.ExecuteScalar<long>("SELECT team_count FROM tier_defs WHERE tier_id = 0;"));

            // Only tiers a franchise actually fields a team in show up for it: Art Club has
            // Elite + Veteran teams, so Legend and Premier must not appear despite having
            // tier definitions.
            var artClubTiers = RosterViewRepository.Load(WithFranchise(db, "Art Club")).Tiers
                .Select(t => t.Tier).ToList();
            Assert.Equal(["Elite", "Veteran"], artClubTiers);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    private static SqliteConnection WithFranchise(SqliteConnection db, string franchiseName)
    {
        SettingsRepository.Set(db, "own_franchise_name", franchiseName);
        return db;
    }

    // The Contracts sheet's Count/Keeper tab has the same 7 columns as the Tier Maker but
    // no tier table beside it, and holds the PREVIOUS tiering — different keeper rounds.
    private static readonly string[][] CountKeeperGrid =
    [
        ["RSC ID", "Player Name", "Base MMR", "Effective MMR", "Tier", "Count", "Keeper"],
        ["RSC005308", "6 lbs of Yeet", "1505", "1490", "Elite", "5", "4"],
        ["RSC014097", "Dizz5625", "1480", "1480", "Elite", "1", "1"],
    ];

    [Fact]
    public async Task RunAsync_WhenTierMakerIsOutdated_ReadsCountKeeperInstead()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options() with { TierMakerOutdated = true };
            var client = Client(options)
                .With(ContractsId, options.CountKeeperRange, CountKeeperGrid)
                .With(ContractsId, options.TierDefsRange, ContractsTiersGrid);

            var result = await new SyncOrchestrator(client, cs, options).RunAsync();

            Assert.Empty(result.Errors);
            Assert.Contains("Contracts · Count/Keeper", result.TabsSynced);
            Assert.DoesNotContain("Tier Maker", result.TabsSynced);

            using var db = new SqliteConnection(cs);
            db.Open();

            // Keeper rounds come from Count/Keeper (4 and 1), not the Tier Maker (2 and 6).
            Assert.Equal(4, db.ExecuteScalar<long>(
                "SELECT keeper_round FROM player_pool WHERE player_name = '6 lbs of Yeet';"));
            Assert.Equal(1, db.ExecuteScalar<long>(
                "SELECT keeper_round FROM player_pool WHERE player_name = 'Dizz5625';"));

            // The MMR on screen stays the Contracts figure (1505). Count/Keeper is the
            // previous tiering, so its effective MMR (1490) must not replace it.
            Assert.Equal(1505, db.ExecuteScalar<double>(
                "SELECT current_mmr FROM player_pool WHERE player_name = '6 lbs of Yeet';"));

            // Team counts still arrive, from the Contracts sheet's Tiers tab.
            Assert.Equal(24, db.ExecuteScalar<long>("SELECT team_count FROM tier_defs WHERE tier_id = 3;"));

            // The active source is recorded so the UI can state where the numbers came from.
            Assert.Equal("Contracts · Count/Keeper", SettingsRepository.Get(db, "keeper_source"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_WhenTierMakerIsCurrent_TierMakerWins()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            // Register Count/Keeper too: it must be ignored, not merely unavailable.
            var client = Client(options).With(ContractsId, options.CountKeeperRange, CountKeeperGrid);

            var result = await new SyncOrchestrator(client, cs, options).RunAsync();

            Assert.Contains("Tier Maker", result.TabsSynced);
            Assert.DoesNotContain("Contracts · Count/Keeper", result.TabsSynced);

            using var db = new SqliteConnection(cs);
            db.Open();
            Assert.Equal(2, db.ExecuteScalar<long>(
                "SELECT keeper_round FROM player_pool WHERE player_name = '6 lbs of Yeet';"));
            Assert.Equal("Tier Maker", SettingsRepository.Get(db, "keeper_source"));

            // The MMR on screen is the Tier Maker's effective MMR (1510), not the Contracts
            // sheet's current MMR (1505), which is still last season's number.
            Assert.Equal(1510, db.ExecuteScalar<double>(
                "SELECT current_mmr FROM player_pool WHERE player_name = '6 lbs of Yeet';"));
            // Someone only the Tier Maker knows about gets an MMR too, rather than a blank.
            Assert.Equal(1100, db.ExecuteScalar<double>(
                "SELECT current_mmr FROM player_pool WHERE player_name = 'Unsigned Prospect';"));
            // And the tier is the Tier Maker's.
            Assert.Equal("Prospect", db.ExecuteScalar<string>(
                """
                SELECT t.name FROM player_pool pp JOIN tiers t ON t.tier_id = pp.tier_id
                WHERE pp.player_name = 'Unsigned Prospect';
                """));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_LoadsPickOwnershipSoKeeperFeasibilityCanBeAnswered()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            var result = await new SyncOrchestrator(Client(options), cs, options).RunAsync();
            Assert.Empty(result.Errors);

            using var db = new SqliteConnection(cs);
            db.Open();

            // Art Club owns rounds 1, 2 and 4 in Elite; round 3 belongs to Buggin Out.
            var owned = DraftPickRepository.OwnedInTier(db, "Art Club", tierId: 3, season: "S27")
                .Select(p => (int)p.Round).OrderBy(r => r).ToList();
            Assert.Equal([1, 2, 4], owned);

            // "6 lbs of Yeet" is a round-2 keeper (Tier Maker) and Art Club holds a round-2
            // pick, so he can be kept. "Dizz5625" is a round-6 keeper with no round-6 pick.
            Assert.Contains(2, owned);
            Assert.DoesNotContain(6, owned);

            // A pick already committed to a keeper is flagged rather than looking spendable.
            var round2 = DraftPickRepository.OwnedInTier(db, "Art Club", 3, "S27").Single(p => p.Round == 2);
            Assert.Equal("6 lbs of Yeet", round2.KeeperNote);

            // Futures land separately and never mix into the current-season inventory.
            Assert.Equal(4, db.ExecuteScalar<int>("SELECT COUNT(*) FROM draft_picks WHERE is_future = 0;"));
            // Three franchise-tier pairs in the fixture (Art Club Elite + Veteran, Buggin Out
            // Elite), each guaranteed rounds 1-5.
            Assert.Equal(15, db.ExecuteScalar<int>("SELECT COUNT(*) FROM draft_picks WHERE is_future = 1;"));

            // The log's verified "received" row moved Buggin Out's Elite 1st to Art Club,
            // and the pick is still named after whoever it originally belonged to.
            var moved = db.QuerySingle<(string Owner, string Origin)>(
                "SELECT fo.franchise_name, fr.franchise_name FROM draft_picks dp " +
                "JOIN franchises fo ON fo.franchise_id = dp.owning_franchise_id " +
                "JOIN franchises fr ON fr.franchise_id = dp.origin_franchise_id " +
                "WHERE dp.is_future = 1 AND dp.tier_id = 3 AND dp.round = 1 " +
                "AND fr.franchise_name = 'Buggin Out';");
            Assert.Equal("Art Club", moved.Owner);
            Assert.Equal("Buggin Out", moved.Origin);

            // The verified "lost" row sent Art Club's Veteran 3rd the other way.
            Assert.Equal("Buggin Out", db.QuerySingle<string>(
                "SELECT fo.franchise_name FROM draft_picks dp " +
                "JOIN franchises fo ON fo.franchise_id = dp.owning_franchise_id " +
                "JOIN franchises fr ON fr.franchise_id = dp.origin_franchise_id " +
                "WHERE dp.is_future = 1 AND dp.tier_id = 4 AND dp.round = 3 " +
                "AND fr.franchise_name = 'Art Club';"));

            // The FALSE row is NOT applied — Buggin Out keeps its Elite 5th until ratified.
            Assert.Equal("Buggin Out", db.QuerySingle<string>(
                "SELECT fo.franchise_name FROM draft_picks dp " +
                "JOIN franchises fo ON fo.franchise_id = dp.owning_franchise_id " +
                "JOIN franchises fr ON fr.franchise_id = dp.origin_franchise_id " +
                "WHERE dp.is_future = 1 AND dp.tier_id = 3 AND dp.round = 5 " +
                "AND fr.franchise_name = 'Buggin Out';"));
            Assert.Contains("awaiting verification", result.FuturesNote);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RosterView_HidesTiersTheFranchiseDoesNotField()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            await new SyncOrchestrator(Client(options), cs, options).RunAsync();

            using var db = new SqliteConnection(cs);
            db.Open();

            // A nameless team row — the shape the removed RosterHub sync used to create —
            // must never present as a tier the franchise fields.
            var artClubId = db.ExecuteScalar<int>("SELECT franchise_id FROM franchises WHERE franchise_name = 'Art Club';");
            db.Execute("INSERT INTO teams (franchise_id, tier_id, name) VALUES (@artClubId, 9, NULL);", new { artClubId });

            var tiers = RosterViewRepository.Load(WithFranchise(db, "Art Club")).Tiers.Select(t => t.Tier).ToList();
            Assert.Equal(["Elite", "Veteran"], tiers);
            Assert.DoesNotContain("Amateur", tiers);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_TagsSbvWithTheSeasonFromTheRpvSheetTitle()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            var result = await new SyncOrchestrator(Client(options), cs, options).RunAsync();

            // The RPV sheet is titled "RSC S26 RPV" while the current season is S27 —
            // SBV must be labelled S26 so the UI never presents it as current.
            Assert.Equal("S26", result.SbvSeason);

            using var db = new SqliteConnection(cs);
            db.Open();
            Assert.Equal("S26", SettingsRepository.Get(db, "sbv_season"));

            var row = db.QuerySingle<(string Season, double Sbv, long PriorTierId)>(
                "SELECT season, sbv, prior_tier_id FROM sbv_snapshots WHERE rsc_id = 'RSC005308';");
            Assert.Equal("S26", row.Season);
            Assert.Equal(83.4, row.Sbv);
            Assert.Equal(4, row.PriorTierId); // Veteran — the tier they played in during S26
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_WarnsRatherThanMislabels_WhenNoSheetCarriesASeason()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            var client = Client(options).WithTitle(RpvId, "Untitled spreadsheet");
            var result = await new SyncOrchestrator(client, cs, options).RunAsync();

            // Better to load nothing and say so than to file the data under a made-up season.
            Assert.Null(result.SbvSeason);
            Assert.Contains(result.Warnings, w => w.Contains("SBV season", StringComparison.OrdinalIgnoreCase));

            using var db = new SqliteConnection(cs);
            db.Open();
            Assert.Equal(0, db.ExecuteScalar<int>("SELECT COUNT(*) FROM sbv_snapshots;"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    /// <summary>
    /// The folder holds a preseason sheet beside the season's own, both naming the same season.
    ///
    /// Both used to be read and stored under that season, so the one the folder happened to list
    /// last won — which is how preseason exhibition games came to be displayed as the regular
    /// season. The season's record has to come from the season's sheet, whichever order they
    /// arrive in.
    /// </summary>
    [Fact]
    public async Task RunAsync_ReadsTheSeasonSheetNotThePreseasonOneBesideIt()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            const string PreseasonId = "rpv-s26-preseason";

            // Same season in both titles; the preseason sheet carries different numbers.
            var preseasonGrid = RpvGrid.Select(r => r.ToArray()).ToArray();
            for (var i = 1; i < preseasonGrid.Length; i++)
            {
                preseasonGrid[i][7] = "99.9";   // SBV
                preseasonGrid[i][9] = "3";      // GP
            }

            // Listed AFTER the real sheet, which is the order that used to lose.
            var folders = new FakeFolderClient(
                new FolderSheet(RpvId, "S26 RSC SBV"),
                new FolderSheet(PreseasonId, "S26 Preseason RSC SBV"));

            var result = await new SyncOrchestrator(
                Client(options)
                    .WithTitle(PreseasonId, "S26 Preseason RSC SBV")
                    .With(PreseasonId, options.SbvPlayerStatsRange, preseasonGrid)
                    .With(PreseasonId, options.RpvStatsRanges[0], StatsGrid),
                cs, options, folders).RunAsync();

            Assert.Empty(result.Errors);
            Assert.Contains(result.Warnings, w => w.Contains("Preseason", StringComparison.OrdinalIgnoreCase));

            using var db = new SqliteConnection(cs);
            db.Open();

            // The season's own numbers, not the preseason sheet's.
            Assert.Equal(83.4, db.ExecuteScalar<double>(
                "SELECT sbv FROM sbv_snapshots WHERE season='S26' AND rsc_id='RSC005308';"));
            Assert.Equal(44, db.ExecuteScalar<long>(
                "SELECT games_played FROM sbv_snapshots WHERE season='S26' AND rsc_id='RSC005308';"));
            Assert.Equal(0, db.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM sbv_snapshots WHERE sbv = 99.9;"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    /// <summary>
    /// The handover from a preseason copy to a season actually being played.
    ///
    /// Until the league rebuilds them, a new season's sheets are last season's numbers under
    /// this season's name, and the app refuses to count that as its own season. The question
    /// this answers is what happens NEXT: once real games appear on those sheets, does it pick
    /// them up on its own, or does someone have to notice and intervene?
    ///
    /// Two syncs against the same folder — the second with the new season's sheet rebuilt with
    /// real games — and the app has to move over by itself.
    /// </summary>
    [Fact]
    public async Task RunAsync_SwitchesToTheNewSeasonOnceItsSheetHasRealGames()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            const string NewRpvId = "rpv-s27";

            // The S27 sheet as it stands in preseason: a copy of S26, same players, same games.
            var copyOfLastSeason = RpvGrid.Select(r => r.ToArray()).ToArray();

            var folders = new FakeFolderClient(
                new FolderSheet(NewRpvId, "RSC S27 RPV"),
                new FolderSheet(RpvId, "RSC S26 RPV"));

            var first = await new SyncOrchestrator(
                Client(options)
                    .WithTitle(NewRpvId, "RSC S27 RPV")
                    .With(NewRpvId, options.SbvPlayerStatsRange, copyOfLastSeason)
                    .With(NewRpvId, options.RpvStatsRanges[0], StatsGrid),
                cs, options, folders).RunAsync();

            Assert.Empty(first.Errors);

            using (var db = new SqliteConnection(cs))
            {
                db.Open();
                // Refused: it is last season's numbers wearing this season's name.
                Assert.Equal(0, db.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sbv_snapshots WHERE season = 'S27';"));
                Assert.Equal(0, db.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM player_stats WHERE season = 'S27';"));
                Assert.True(db.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sbv_snapshots WHERE season = 'S26';") > 0);
            }
            Assert.Contains(first.Warnings, w => w.Contains("S27") && w.Contains("SBV"));

            // The league rebuilds the sheet and games start being played: different games, so
            // no longer a copy of anything.
            var played = RpvGrid.Select(r => r.ToArray()).ToArray();
            for (var i = 1; i < played.Length; i++)
            {
                played[i][7] = "12.5";   // SBV
                played[i][9] = "6";      // GP — the column the copy check keys on
            }

            var second = await new SyncOrchestrator(
                Client(options)
                    .WithTitle(NewRpvId, "RSC S27 RPV")
                    .With(NewRpvId, options.SbvPlayerStatsRange, played)
                    .With(NewRpvId, options.RpvStatsRanges[0], StatsGrid),
                cs, options, folders).RunAsync();

            Assert.Empty(second.Errors);

            using (var db = new SqliteConnection(cs))
            {
                db.Open();
                // Moved over on its own, with no intervention between the two runs.
                Assert.True(db.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sbv_snapshots WHERE season = 'S27';") > 0);
                Assert.Equal("S27", db.ExecuteScalar<string>(
                    "SELECT season FROM sbv_snapshots ORDER BY season_num DESC LIMIT 1;"));
                Assert.Equal(12.5, db.ExecuteScalar<double>(
                    "SELECT sbv FROM sbv_snapshots WHERE season = 'S27' LIMIT 1;"));

                // And last season is still there — moving on does not throw away the history.
                Assert.True(db.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sbv_snapshots WHERE season = 'S26';") > 0);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_FallsBackToAPlayersMostRecentSeason()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            const string OldRpvId = "rpv-s24";

            // 6 lbs of Yeet appears in both seasons; Mosaic Guy only in the older one.
            var oldGrid = new[]
            {
                new[] { "Tier", "RSC ID", "Name", "Team(s)", "Conference", "SBV", "GP", "IDR", "RPV", "GP" },
                new[] { "Prospect", "RSC005308", "6 lbs of Yeet", "Old Team", "Lunar", "11.1", "30", "40", "41", "30" },
                new[] { "Contender", "RSC009001", "Mosaic Guy", "Old Team", "Solar", "22.2", "28", "35", "36", "28" },
            };

            var client = Client(options)
                .WithTitle(OldRpvId, "RSC S24 RPV")
                .With(OldRpvId, options.SbvPlayerStatsRange, oldGrid);

            // A folder holding both season sheets — this is how a new season is picked up.
            var folders = new FakeFolderClient(
                new FolderSheet(RpvId, "RSC S26 RPV"),
                new FolderSheet(OldRpvId, "RSC S24 RPV"));

            var result = await new SyncOrchestrator(client, cs, options, folders).RunAsync();
            Assert.Empty(result.Errors);
            Assert.Equal("S26", result.SbvSeason); // newest loaded

            using var db = new SqliteConnection(cs);
            db.Open();
            Assert.Equal(2, db.ExecuteScalar<int>("SELECT COUNT(DISTINCT season) FROM sbv_snapshots;"));

            // Shortlist both players and confirm each resolves to its own latest season.
            ShortlistRepository.Add(db, "Art Club", 3, "RSC005308", "6 lbs of Yeet");
            ShortlistRepository.Add(db, "Art Club", 3, "RSC009001", "Mosaic Guy");
            var entries = ShortlistRepository.List(db, "Art Club", 3, "S26")
                .ToDictionary(e => e.PlayerName);

            // In S26, so uses it.
            Assert.Equal("S26", entries["6 lbs of Yeet"].SbvSeason);
            Assert.Equal(83.4, entries["6 lbs of Yeet"].Sbv);

            // Absent from S26 — falls back to S24, labelled as such rather than shown blank.
            Assert.Equal("S24", entries["Mosaic Guy"].SbvSeason);
            Assert.Equal(22.2, entries["Mosaic Guy"].Sbv);
            Assert.Equal("Contender", entries["Mosaic Guy"].PriorTier);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_LoadsPerSeasonStats_KeepingBothTiersAPlayerAppearedIn()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            var result = await new SyncOrchestrator(Client(options), cs, options).RunAsync();
            Assert.Empty(result.Errors);

            using var db = new SqliteConnection(cs);
            db.Open();

            // Two rows for one player in one season, because he played in two tiers. Keying
            // on player+season alone would silently lose one.
            Assert.Equal(2, db.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM player_stats WHERE rsc_id = 'RSC077777' AND season = 'S26';"));

            var elite = db.QuerySingle(
                """
                SELECT games_played AS Gp, win_pct AS WinPct, score AS Score, score_pg AS ScorePg,
                       shooting_pct AS ShotPct, demos_inflicted AS Di, demos_taken AS Dt,
                       saviors AS Saviors, team AS Team
                FROM player_stats WHERE rsc_id = 'RSC077777' AND season = 'S26' AND tier_id = 3;
                """);

            Assert.Equal(46, (long)elite.Gp);
            Assert.Equal(0.587, (double)elite.WinPct, 3);
            // Totals and per-game rates both come straight from the sheet rather than one
            // being recomputed, so the app agrees with what a GM sees in the spreadsheet.
            Assert.Equal(18730.0, (double)elite.Score);
            Assert.Equal(407.17, (double)elite.ScorePg, 2);
            Assert.Equal(0.37, (double)elite.ShotPct, 2);
            Assert.Equal("Pixel Picassos", (string)elite.Team);
            // Demos and the accolade counts live only on the RPV sheets, so a season sheet
            // leaves them null rather than guessing at zero.
            Assert.Null(elite.Di);
            Assert.Null(elite.Dt);
            Assert.Null(elite.Saviors);

            // The note says what happened to stats, not just SBV.
            Assert.Contains("stats:", result.SbvNote);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_StampsDiscordIdsOntoPoolPlayersOnly()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            var result = await new SyncOrchestrator(Client(options), cs, options).RunAsync();
            Assert.Empty(result.Errors);

            using var db = new SqliteConnection(cs);
            db.Open();

            // A pool player in the registry gets the ID the trade message pings.
            Assert.Equal("491861366001369109", db.QuerySingle<string>(
                "SELECT discord_id FROM player_pool WHERE player_name = '6 lbs of Yeet';"));

            // "n/a" in the ID column isn't a snowflake, so it's left null rather than
            // producing "<@n/a>" in a trade message.
            Assert.Null(db.QuerySingle<string?>(
                "SELECT discord_id FROM player_pool WHERE player_name = 'Dizz5625';"));

            // The registry covers everyone who ever signed. Importing all of them would
            // flood player search with people who aren't in the league.
            Assert.Equal(0, db.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM player_pool WHERE rsc_id = 'RSC099999';"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_DoesNotRereadSeasonsItAlreadyHas()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            const string OldRpvId = "rpv-s24";
            var oldGrid = new[]
            {
                new[] { "Tier", "RSC ID", "Name", "Team(s)", "Conference", "SBV", "GP", "IDR", "RPV", "GP" },
                new[] { "Contender", "RSC009001", "Mosaic Guy", "Old Team", "Solar", "22.2", "28", "35", "36", "28" },
            };

            var folders = new FakeFolderClient(
                new FolderSheet(RpvId, "RSC S26 RPV"),
                new FolderSheet(OldRpvId, "RSC S24 RPV"));

            // First run has nothing stored, so both seasons are pulled.
            var first = Client(options).WithTitle(OldRpvId, "RSC S24 RPV")
                .With(OldRpvId, options.SbvPlayerStatsRange, oldGrid);
            var firstResult = await new SyncOrchestrator(first, cs, options, folders).RunAsync();

            Assert.Empty(firstResult.Errors);
            Assert.Contains(OldRpvId, first.Reads);
            Assert.Contains(RpvId, first.Reads);

            // Second run: S24 is finished and already stored, so its sheet is not fetched
            // again. S26 is the newest, so it still is — that's the one that can gain games.
            var second = Client(options).WithTitle(OldRpvId, "RSC S24 RPV")
                .With(OldRpvId, options.SbvPlayerStatsRange, oldGrid);
            var secondResult = await new SyncOrchestrator(second, cs, options, folders).RunAsync();

            Assert.Empty(secondResult.Errors);
            // S24's SBV is stored, so that tab is not fetched again...
            Assert.DoesNotContain($"{OldRpvId}!{options.SbvPlayerStatsRange}", second.ReadKeys);
            // ...while S26, the newest, always is, because it can still be gaining games.
            Assert.Contains($"{RpvId}!{options.SbvPlayerStatsRange}", second.ReadKeys);

            // Skipping a read must not lose the data or the season labelling.
            Assert.Equal("S26", secondResult.SbvSeason);
            Assert.Contains("already stored", secondResult.SbvNote);

            using var db = new SqliteConnection(cs);
            db.Open();
            Assert.Equal(2, db.ExecuteScalar<int>("SELECT COUNT(DISTINCT season) FROM sbv_snapshots;"));
            Assert.Equal(22.2, db.ExecuteScalar<double>(
                "SELECT sbv FROM sbv_snapshots WHERE rsc_id = 'RSC009001' AND season = 'S24';"));
            Assert.Equal("S26,S24", SettingsRepository.Get(db, "sbv_seasons_loaded"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_ReportsProgressThatOnlyEverMovesForward()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();

            // Progress<T> raises its callback on a pool thread, so the list is written from one
            // thread while the assertions below read it. Guarding both sides is not paperwork:
            // an unsynchronised List<T> here fails intermittently and looks like a sync bug.
            var received = new List<SyncProgress>();
            var gate = new object();
            var progress = new Progress<SyncProgress>(p => { lock (gate) received.Add(p); });
            List<SyncProgress> Snapshot() { lock (gate) return [.. received]; }

            var result = await new SyncOrchestrator(Client(options), cs, options).RunAsync(progress);

            // Reports can still land after RunAsync returns, so wait for them rather than race.
            // Count DISTINCT steps, not reports: the SBV step reports once per season, so a
            // raw count reaches the target before every step has been heard from.
            for (var i = 0; i < 200 && Snapshot().Select(p => p.Step).Distinct().Count() < SyncOrchestrator.TotalSteps; i++)
                await Task.Delay(10);

            var seen = Snapshot();
            Assert.Equal(SyncOrchestrator.TotalSteps, result.TabsSynced.Count);

            // Every dataset announced itself exactly once. Compared as a SET, not a sequence:
            // Progress<T> hands each callback to the thread pool, so two steps finishing
            // microseconds apart can be DELIVERED swapped even though they were RAISED in
            // order. Asserting arrival order tests the thread pool, not the sync — and the bar
            // is guarded against that reordering in sync.js instead.
            Assert.Equal(
                Enumerable.Range(1, SyncOrchestrator.TotalSteps),
                seen.Select(p => p.Step).Distinct().OrderBy(s => s));
            Assert.All(seen, p => Assert.Equal(SyncOrchestrator.TotalSteps, p.TotalSteps));
            Assert.All(seen, p => Assert.False(string.IsNullOrWhiteSpace(p.Label)));

            // What the bar actually depends on: a later step never reports a smaller fraction.
            var fractions = seen.OrderBy(p => p.Step).ThenBy(p => p.SubDone)
                .Select(p => p.Fraction).ToList();
            Assert.Equal(fractions.OrderBy(f => f), fractions);
            Assert.All(fractions, f => Assert.InRange(f, 0, 1));

            // The last dataset must not report 100% — the bar only fills once the run
            // actually returns, so it can't sit at "done" while work is still going.
            Assert.True(fractions.Last() < 1.0);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_ProgressStillCompletes_WhenATabFails()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            // Contracts unregistered, so that step throws mid-run.
            var client = new FakeSheetsClient()
                .WithTitle(RpvId, "RSC S26 RPV")
                .With(ContractsId, options.FranchisesRange, FranchisesGrid)
                .With(ContractsId, options.TeamsRange, TeamsGrid)
                .With(TierMakerId, options.TierMakerRange, TierMakerGrid)
                .With(RpvId, options.SbvPlayerStatsRange, RpvGrid)
                .With(RpvId, options.RpvStatsRanges[0], StatsGrid)
                .With(DraftId, options.PicksRange, PicksGrid)
                .With(FuturesId, options.FuturesLogRange, FuturesGrid)
                .With(MembersId, options.MembersRange, MembersGrid);

            // Written from the pool thread that Progress<T> raises on, read from this one.
            var received = new List<SyncProgress>();
            var gate = new object();
            List<SyncProgress> Snapshot() { lock (gate) return [.. received]; }

            await new SyncOrchestrator(client, cs, options)
                .RunAsync(new Progress<SyncProgress>(p => { lock (gate) received.Add(p); }));

            // The last report can land after RunAsync returns, so wait for it.
            for (var i = 0; i < 200 && Snapshot().Select(p => p.Step).Distinct().Count() < SyncOrchestrator.TotalSteps; i++)
                await Task.Delay(10);

            // A failed step must not stall the count, or the bar would stick part-way.
            Assert.Equal(SyncOrchestrator.TotalSteps, Snapshot().Select(p => p.Step).Max());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task RunAsync_OneTabFailing_DoesNotBlockTheOthers()
    {
        var dbPath = NewTempDb();
        var cs = $"Data Source={dbPath}";
        try
        {
            var options = Options();
            // Register everything except the Contracts range, so that tab alone throws.
            var client = new FakeSheetsClient()
                .WithTitle(RpvId, "RSC S26 RPV")
                .With(ContractsId, options.FranchisesRange, FranchisesGrid)
                .With(ContractsId, options.TeamsRange, TeamsGrid)
                .With(TierMakerId, options.TierMakerRange, TierMakerGrid)
                .With(RpvId, options.SbvPlayerStatsRange, RpvGrid)
                .With(RpvId, options.RpvStatsRanges[0], StatsGrid)
                .With(DraftId, options.PicksRange, PicksGrid)
                .With(FuturesId, options.FuturesLogRange, FuturesGrid)
                .With(MembersId, options.MembersRange, MembersGrid);

            var result = await new SyncOrchestrator(client, cs, options).RunAsync();

            Assert.Contains("Teams", result.TabsSynced);
            Assert.Contains("SBV seasons", result.TabsSynced);
            Assert.DoesNotContain("Contracts", result.TabsSynced);
            Assert.Single(result.Errors);

            using var db = new SqliteConnection(cs);
            db.Open();
            // Only the Tier Maker's players landed; the Contracts pull failed on its own.
            Assert.Equal(4, db.ExecuteScalar<int>("SELECT COUNT(*) FROM player_pool;"));
            Assert.Equal("partial", db.QuerySingle<string>(
                "SELECT status FROM sync_runs ORDER BY sync_run_id DESC LIMIT 1;"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
        }
    }
}
