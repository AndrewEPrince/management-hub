using Dapper;
using GMHub.Core.Domain;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// Simulates a draft actually running, which is the case the app cannot be checked against by
/// hand: by the time anyone looks, the picks have all been made and every value is settled.
/// These walk a player from draft-eligible to signed the way a real pick does, one step at a
/// time, and assert what the app would show at each point.
/// </summary>
public class DraftInviteRepositoryTests : IDisposable
{
    private const string Mine = "Tyrants of the Sea";
    private const string Rival = "Buggin Out";
    private const int PremierTier = 1;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"gmhub-draft-{Guid.NewGuid():N}.db");
    private readonly SqliteConnection _db;

    public DraftInviteRepositoryTests()
    {
        DbInitializer.Initialize($"Data Source={_path}");
        _db = new SqliteConnection($"Data Source={_path}");
        _db.Open();

        foreach (var (name, id) in new[] { (Mine, 1), (Rival, 2) })
        {
            _db.Execute(
                "INSERT INTO franchises (franchise_id, franchise_name, gm_display_name, prefix) VALUES (@id, @name, 'dyl', 'FSH');",
                new { id, name });
            _db.Execute(
                "INSERT INTO teams (franchise_id, tier_id, name) VALUES (@id, @tier, @team);",
                new { id, tier = PremierTier, team = name == Mine ? "Krakens" : "Long Beards" });
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch { }
    }

    /// <summary>Adds an undrafted player to the pool — how everyone starts on draft night.</summary>
    private void DraftEligible(string rscId, string name, string? discordId = "123456789012345678")
        => _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, tier_id, contract_status, discord_id, synced_at)
            VALUES (@rscId, @name, @tier, 'Draft Eligible', @discordId, 'now');
            """, new { rscId, name, tier = PremierTier, discordId });

    /// <summary>The pick itself: the Contracts sheet moves them onto a franchise.</summary>
    private void Drafted(string rscId, string franchise, string team)
        => _db.Execute(
            """
            UPDATE player_pool SET franchise_name = @franchise, team_name = @team,
                   contract_status = 'Rostered'
            WHERE rsc_id = @rscId;
            """, new { rscId, franchise, team });

    private static string Now => DateTime.UtcNow.ToString("O");

    // ---- detection ----

    [Fact]
    public void APickMadeAfterTrackingStarts_IsDetectedAsNew()
    {
        DraftEligible("RSC1", "flash.");
        DraftEligible("RSC2", "BawaRL");

        // Tracking begins before the draft: nobody is signed, so there is no baseline.
        Assert.Empty(DraftInviteRepository.Reconcile(_db, Mine, Now));

        Drafted("RSC1", Mine, "Krakens");
        var fresh = DraftInviteRepository.Reconcile(_db, Mine, Now);

        Assert.Equal(["RSC1"], fresh);
        var pick = Assert.Single(DraftInviteRepository.List(_db, Mine));
        Assert.Equal("flash.", pick.PlayerName);
        Assert.Equal(1, pick.IsPick);
    }

    /// <summary>
    /// The detail that makes the welcome message correct: the TEAM, not just the franchise.
    /// The message says "...our Premier team, Krakens!", and the team comes from a join that
    /// has to line up franchise and tier together.
    /// </summary>
    [Fact]
    public void ADetectedPick_CarriesTheTierAndTeamTheMessageNeeds()
    {
        DraftEligible("RSC1", "flash.");
        DraftInviteRepository.Reconcile(_db, Mine, Now);
        Drafted("RSC1", Mine, "Krakens");
        DraftInviteRepository.Reconcile(_db, Mine, Now);

        var pick = Assert.Single(DraftInviteRepository.List(_db, Mine));
        Assert.Equal("Premier", pick.Tier);
        Assert.Equal("Krakens", pick.Team);
        Assert.Equal("123456789012345678", pick.DiscordId);

        var message = InviteTemplate.Render(
            "Congratulations, {player}! We've drafted you to {franchise}'s {tier} team, {team}!",
            new InviteFacts(pick.PlayerName, Mine, "FSH", "dyl", pick.Tier, pick.Team, "https://discord.gg/x"));

        Assert.Equal(
            "Congratulations, flash.! We've drafted you to Tyrants of the Sea's Premier team, Krakens!",
            message);
        Assert.Empty(InviteTemplate.UnknownTags(message));
    }

    [Fact]
    public void APlayerDraftedByAnotherFranchise_IsNotOneOfOurPicks()
    {
        DraftEligible("RSC1", "J3");
        DraftInviteRepository.Reconcile(_db, Mine, Now);

        Drafted("RSC1", Rival, "Long Beards");

        Assert.Empty(DraftInviteRepository.Reconcile(_db, Mine, Now));
        Assert.Empty(DraftInviteRepository.List(_db, Mine));
    }

    /// <summary>
    /// Polling every ten seconds means the same signing is seen over and over. It must be
    /// reported new exactly once, or the screen would keep announcing a pick already handled.
    /// </summary>
    [Fact]
    public void RepeatedPolling_ReportsAPickAsNewOnlyOnce()
    {
        DraftEligible("RSC1", "flash.");
        DraftInviteRepository.Reconcile(_db, Mine, Now);
        Drafted("RSC1", Mine, "Krakens");

        Assert.Single(DraftInviteRepository.Reconcile(_db, Mine, Now));
        Assert.Empty(DraftInviteRepository.Reconcile(_db, Mine, Now));
        Assert.Empty(DraftInviteRepository.Reconcile(_db, Mine, Now));
        Assert.Single(DraftInviteRepository.List(_db, Mine));
    }

    /// <summary>
    /// The exact race that makes an unfinished message possible: Contracts has moved the player
    /// onto the franchise, but the tier has not resolved yet, so there is no team to name. The
    /// row must still appear — and the message it produces must be visibly incomplete rather
    /// than quietly wrong, which is what the copy guard keys off.
    /// </summary>
    [Fact]
    public void APickSeenBeforeItsTierResolves_ProducesAMessageWithVisibleGaps()
    {
        // Tracking starts before the draft, with nothing signed — the state this whole feature
        // is set up in, and the one that used to swallow the first pick.
        DraftInviteRepository.Reconcile(_db, Mine, Now);

        _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, franchise_name, contract_status, synced_at)
            VALUES ('RSC1', 'flash.', @Mine, 'Rostered', 'now');
            """, new { Mine });

        var fresh = DraftInviteRepository.Reconcile(_db, Mine, Now);
        Assert.Equal(["RSC1"], fresh);

        var pick = Assert.Single(DraftInviteRepository.List(_db, Mine));
        Assert.Null(pick.Tier);
        Assert.Null(pick.Team);

        var message = InviteTemplate.Render(
            "drafted you to {franchise}'s {tier} team, {team}!",
            new InviteFacts(pick.PlayerName, Mine, "FSH", "dyl", pick.Tier, pick.Team, "x"));

        // Left visible on purpose — this is what stops the app pasting a half-built welcome.
        Assert.Contains("{tier}", message);
        Assert.Contains("{team}", message);
    }

    /// <summary>...and once the tier lands on the next poll, the same row fills itself in.</summary>
    [Fact]
    public void OnceTheTierResolves_TheExistingRowIsCompletedRatherThanDuplicated()
    {
        DraftInviteRepository.Reconcile(_db, Mine, Now);   // baseline first, nothing signed

        _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, franchise_name, contract_status, synced_at)
            VALUES ('RSC1', 'flash.', @Mine, 'Rostered', 'now');
            """, new { Mine });
        DraftInviteRepository.Reconcile(_db, Mine, Now);

        _db.Execute("UPDATE player_pool SET tier_id = @tier, team_name = 'Krakens' WHERE rsc_id = 'RSC1';",
            new { tier = PremierTier });
        DraftInviteRepository.Reconcile(_db, Mine, Now);

        var pick = Assert.Single(DraftInviteRepository.List(_db, Mine));
        Assert.Equal("Premier", pick.Tier);
        Assert.Equal("Krakens", pick.Team);
    }

    // ---- baseline ----

    /// <summary>
    /// Turning tracking on mid-preseason must not present the returning roster as fresh picks
    /// owed a welcome message.
    /// </summary>
    [Fact]
    public void PlayersAlreadySignedWhenTrackingStarts_AreBaselineNotPicks()
    {
        DraftEligible("RSC1", "Returning");
        Drafted("RSC1", Mine, "Krakens");

        Assert.Empty(DraftInviteRepository.Reconcile(_db, Mine, Now));
        Assert.Empty(DraftInviteRepository.List(_db, Mine));
        Assert.Single(DraftInviteRepository.List(_db, Mine, picksOnly: false));

        // ...and a genuine pick made afterwards still registers.
        DraftEligible("RSC2", "New guy");
        Drafted("RSC2", Mine, "Krakens");
        Assert.Equal(["RSC2"], DraftInviteRepository.Reconcile(_db, Mine, Now));
    }

    // ---- the draft board ----

    [Fact]
    public void RecordPick_StoresTheRoundAndPickAndOverridesAnInferredEntry()
    {
        DraftEligible("RSC1", "flash.");
        DraftInviteRepository.Reconcile(_db, Mine, Now);
        Drafted("RSC1", Mine, "Krakens");
        DraftInviteRepository.Reconcile(_db, Mine, Now);

        using (var tx = _db.BeginTransaction())
        {
            DraftInviteRepository.RecordPick(_db, tx, Mine, "RSC1", "flash.", "Premier", "Krakens",
                "123456789012345678", round: 1, pick: 1, Now);
            tx.Commit();
        }

        var pick = Assert.Single(DraftInviteRepository.List(_db, Mine));
        Assert.Equal(1, pick.Round);
        Assert.Equal(1, pick.Pick);
    }

    [Fact]
    public void Picks_AreListedInDraftOrder()
    {
        foreach (var (id, name, round, pick) in new[]
        {
            ("RSC3", "third", 2, 38), ("RSC1", "first", 1, 1), ("RSC2", "second", 1, 12),
        })
        {
            DraftEligible(id, name);
            Drafted(id, Mine, "Krakens");
            using var tx = _db.BeginTransaction();
            DraftInviteRepository.RecordPick(_db, tx, Mine, id, name, "Premier", "Krakens", null, round, pick, Now);
            tx.Commit();
        }

        Assert.Equal(["first", "second", "third"],
            DraftInviteRepository.List(_db, Mine).Select(p => p.PlayerName));
    }

    [Fact]
    public void InvitedAndJoined_PersistAcrossFurtherPolling()
    {
        DraftEligible("RSC1", "flash.");
        DraftInviteRepository.Reconcile(_db, Mine, Now);
        Drafted("RSC1", Mine, "Krakens");
        DraftInviteRepository.Reconcile(_db, Mine, Now);

        DraftInviteRepository.SetInvited(_db, "RSC1", true);
        DraftInviteRepository.Reconcile(_db, Mine, Now);   // the poll ticks again

        var pick = Assert.Single(DraftInviteRepository.List(_db, Mine));
        Assert.Equal(1, pick.Invited);
        Assert.Equal(0, pick.Joined);
    }
}
