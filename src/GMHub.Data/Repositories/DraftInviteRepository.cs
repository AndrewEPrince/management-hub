using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public sealed class DraftInvite
{
    public string RscId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public string? Tier { get; set; }
    public string? Team { get; set; }
    public string? DiscordId { get; set; }
    public string FirstSeen { get; set; } = string.Empty;
    public long IsPick { get; set; }
    public long? Round { get; set; }
    public long? Pick { get; set; }
    public long Invited { get; set; }
    public long Joined { get; set; }
}

/// <summary>
/// Who your franchise has drafted, and how far the welcome has got. App-local — no sheet
/// records whether you DM'd someone.
/// </summary>
public static class DraftInviteRepository
{
    /// <summary>
    /// Reconciles the tracked list against who is currently signed to the franchise.
    ///
    /// The first call for a franchise records everyone already signed as a BASELINE rather
    /// than a pick, because switching this on mid-preseason otherwise presents the whole
    /// returning roster as freshly drafted players owed a welcome message.
    /// </summary>
    /// <returns>The rsc_ids newly detected as picks on this call.</returns>
    public static IReadOnlyList<string> Reconcile(
        SqliteConnection connection, string franchise, string now)
    {
        var tracked = connection.Query<string>(
            "SELECT rsc_id FROM draft_invites WHERE franchise_name = @franchise;",
            new { franchise }).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Whether the baseline has been taken is RECORDED, not inferred from whether any rows
        // exist. Inferring it breaks in exactly the situation this feature is for: start
        // tracking before a draft, when nothing is signed yet, and "no rows" stays true — so
        // the first pick of the draft is filed as baseline and never announced.
        var baselineKey = BaselineKey(franchise);
        var baselined = SettingsRepository.Get(connection, baselineKey) == "true";
        var firstRun = !baselined;

        // Team name comes from the franchise's team in that tier, which is what the message
        // says ("...our Elite team, Barracudas"). The franchise name alone would not do.
        var signed = connection.Query(
            """
            SELECT pp.rsc_id AS RscId, pp.player_name AS PlayerName, t.name AS Tier,
                   tm.name AS Team, pp.discord_id AS DiscordId
            FROM player_pool pp
            LEFT JOIN tiers t ON t.tier_id = pp.tier_id
            LEFT JOIN franchises f ON f.franchise_name = pp.franchise_name
            LEFT JOIN teams tm ON tm.franchise_id = f.franchise_id AND tm.tier_id = pp.tier_id
            WHERE pp.franchise_name = @franchise;
            """, new { franchise }).ToList();

        var fresh = new List<string>();
        using var tx = connection.BeginTransaction();

        foreach (var p in signed)
        {
            var rscId = (string)p.RscId;
            if (tracked.Contains(rscId))
            {
                // Keep the details current — a player can be moved between tiers after the
                // pick, and the message should name where they actually ended up.
                connection.Execute(
                    """
                    UPDATE draft_invites SET player_name = @PlayerName, tier = @Tier,
                           team = @Team, discord_id = @DiscordId
                    WHERE rsc_id = @RscId;
                    """,
                    new { RscId = rscId, p.PlayerName, p.Tier, p.Team, p.DiscordId }, tx);
                continue;
            }

            connection.Execute(
                """
                INSERT INTO draft_invites
                    (rsc_id, franchise_name, player_name, tier, team, discord_id, first_seen, is_pick)
                VALUES (@RscId, @franchise, @PlayerName, @Tier, @Team, @DiscordId, @now, @isPick);
                """,
                new { RscId = rscId, franchise, p.PlayerName, p.Tier, p.Team, p.DiscordId, now, isPick = firstRun ? 0 : 1 }, tx);

            if (!firstRun) fresh.Add(rscId);
        }

        tx.Commit();

        // Set AFTER the baseline rows land, so a crash midway retries the baseline rather than
        // resuming as though it had been taken and turning the remaining roster into picks.
        if (firstRun) SettingsRepository.Set(connection, baselineKey, "true");

        return fresh;
    }

    private static string BaselineKey(string franchise) => $"draft_baselined_{franchise}";

    /// <summary>
    /// Records a draft pick from the franchise's own draft board, which is the only source that
    /// ties a pick number to the player taken with it. Overrides anything inferred from roster
    /// changes: an explicit board entry is a fact, whereas "appeared on the roster" is a guess
    /// that cannot tell a pick from a free-agent signing.
    /// </summary>
    public static void RecordPick(
        SqliteConnection connection, SqliteTransaction transaction, string franchise,
        string rscId, string playerName, string? tier, string? team, string? discordId,
        int? round, int? pick, string now)
        => connection.Execute(
            """
            INSERT INTO draft_invites
                (rsc_id, franchise_name, player_name, tier, team, discord_id, first_seen,
                 is_pick, round, pick)
            VALUES (@rscId, @franchise, @playerName, @tier, @team, @discordId, @now, 1, @round, @pick)
            ON CONFLICT(rsc_id) DO UPDATE SET
                franchise_name = excluded.franchise_name,
                player_name    = excluded.player_name,
                tier           = COALESCE(excluded.tier, draft_invites.tier),
                team           = COALESCE(excluded.team, draft_invites.team),
                discord_id     = COALESCE(excluded.discord_id, draft_invites.discord_id),
                is_pick        = 1,
                round          = excluded.round,
                pick           = excluded.pick;
            """,
            new { rscId, franchise, playerName, tier, team, discordId, round, pick, now },
            transaction);

    /// <param name="picksOnly">
    /// True hides the baseline roster, leaving only players drafted since tracking began.
    /// </param>
    public static IReadOnlyList<DraftInvite> List(
        SqliteConnection connection, string franchise, bool picksOnly = true)
        => connection.Query<DraftInvite>(
            """
            SELECT rsc_id AS RscId, player_name AS PlayerName, tier AS Tier, team AS Team,
                   discord_id AS DiscordId, first_seen AS FirstSeen, is_pick AS IsPick,
                   round AS Round, pick AS Pick, invited AS Invited, joined AS Joined
            FROM draft_invites
            WHERE franchise_name = @franchise AND (@picksOnly = 0 OR is_pick = 1)
            -- By pick order where known, so the list reads the way the draft ran. Anything
            -- without a pick (a signing, or a board not yet read) sorts after, newest first.
            ORDER BY (round IS NULL), round, pick, first_seen DESC, player_name;
            """, new { franchise, picksOnly = picksOnly ? 1 : 0 }).ToList();

    public static void SetInvited(SqliteConnection connection, string rscId, bool value)
        => connection.Execute(
            "UPDATE draft_invites SET invited = @v WHERE rsc_id = @rscId;",
            new { rscId, v = value ? 1 : 0 });

    public static void SetJoined(SqliteConnection connection, string rscId, bool value)
        => connection.Execute(
            "UPDATE draft_invites SET joined = @v WHERE rsc_id = @rscId;",
            new { rscId, v = value ? 1 : 0 });

    /// <summary>
    /// Forgets everything tracked for a franchise, so the next reconcile re-baselines. What
    /// you need between one draft and the next — otherwise last season's picks stay listed.
    /// </summary>
    public static void Reset(SqliteConnection connection, string franchise)
    {
        connection.Execute(
            "DELETE FROM draft_invites WHERE franchise_name = @franchise;", new { franchise });
        // Clearing the marker too, so the next reconcile takes a fresh baseline. Leaving it set
        // would turn the entire existing roster into "picks" the moment the list was rebuilt.
        connection.Execute(
            "DELETE FROM app_settings WHERE key = @key;", new { key = BaselineKey(franchise) });
    }
}
