using Dapper;
using GMHub.Data;
using GMHub.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

/// <summary>
/// The squad shown beside a team's schedule.
///
/// It used to be read from the season's stats alone, which silently dropped anyone yet to play a
/// game — so a four-man roster showed three, and the missing one was whoever you would most want
/// to look up. The roster and the stats are different questions and the squad needs both: who is
/// signed here, and what each of them has done.
/// </summary>
public class TeamSquadTests : IDisposable
{
    private const string Team = "Giant Squids";
    private const string Current = "S27";
    private readonly string _dbPath;
    private readonly SqliteConnection _db;

    public TeamSquadTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"gmhub_sq_{Guid.NewGuid():N}.db");
        DbInitializer.Initialize($"Data Source={_dbPath}");
        _db = new SqliteConnection($"Data Source={_dbPath}");
        _db.Open();
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private void OnRoster(string rscId, string name, string team = Team, int mmr = 1500) =>
        _db.Execute(
            """
            INSERT INTO player_pool (rsc_id, player_name, franchise_name, team_name, tier_id,
                                     base_mmr, current_mmr, contract_status, synced_at)
            VALUES (@rscId, @name, 'Tyrants of the Sea', @team, 2, @mmr, @mmr, 'Rostered', 'now');
            """, new { rscId, name, team, mmr });

    private void Played(string rscId, string name, string season, int gp, int wins, int losses,
                        string team = Team) =>
        _db.Execute(
            """
            INSERT INTO player_stats (rsc_id, season, season_num, tier_id, player_name, team,
                                      games_played, wins, losses, goals, assists, saves, synced_at)
            VALUES (@rscId, @season, @num, 2, @name, @team, @gp, @wins, @losses, 5, 4, 6, 'now');
            """, new { rscId, season, num = int.Parse(season.TrimStart('S')), name, team, gp, wins, losses });

    [Fact]
    public void APlayerOnTheRosterWithNoGamesIsStillInTheSquad()
    {
        OnRoster("RSC1", "Played A", mmr: 1600);
        OnRoster("RSC2", "Played B", mmr: 1550);
        OnRoster("RSC3", "Played C", mmr: 1520);
        OnRoster("RSC4", "Joe Mama", mmr: 1500);   // signed, yet to appear
        Played("RSC1", "Played A", Current, 3, 2, 1);
        Played("RSC2", "Played B", Current, 3, 2, 1);
        Played("RSC3", "Played C", Current, 3, 2, 1);

        var squad = StandingsRepository.TeamPlayers(_db, Current, Team, Current);

        Assert.Equal(4, squad.Count);
        var joe = Assert.Single(squad, p => p.PlayerName == "Joe Mama");
        Assert.Equal(1, joe.FromRoster);   // marked as yet to play
        Assert.Null(joe.GamesPlayed);
        Assert.Equal(1500, joe.Mmr);
    }

    [Fact]
    public void PlayersWhoHavePlayedComeFirst_WithTheRestBelow()
    {
        OnRoster("RSC1", "Benched");
        OnRoster("RSC2", "Regular");
        Played("RSC2", "Regular", Current, 6, 4, 2);

        var squad = StandingsRepository.TeamPlayers(_db, Current, Team, Current);

        Assert.Equal("Regular", squad[0].PlayerName);
        Assert.Equal("Benched", squad[1].PlayerName);
    }

    /// <summary>
    /// Someone traded away is off the team, however many games they played in its shirt. The
    /// Contracts sheet says who plays here now, and the squad is that list — their games still
    /// count towards the team's record, which is what the standings show.
    /// </summary>
    [Fact]
    public void SomeoneWhoPlayedButHasSinceLeftIsNotInTheSquad()
    {
        OnRoster("RSC1", "Still here");
        Played("RSC1", "Still here", Current, 4, 2, 2);
        Played("RSC9", "Traded away", Current, 2, 1, 1);   // no roster row any more

        var squad = StandingsRepository.TeamPlayers(_db, Current, Team, Current);

        Assert.Equal("Still here", Assert.Single(squad).PlayerName);
        Assert.DoesNotContain(squad, p => p.PlayerName == "Traded away");
    }

    /// <summary>
    /// The other side of that: a past season has no roster to read from, so it has to be
    /// whoever played — including people who have since left the league entirely.
    /// </summary>
    [Fact]
    public void APastSeasonKeepsWhoeverPlayed_EvenIfTheyHaveSinceLeft()
    {
        Played("RSC9", "Long gone", "S26", 20, 10, 10);

        var past = StandingsRepository.TeamPlayers(_db, "S26", Team, Current);

        Assert.Equal("Long gone", Assert.Single(past).PlayerName);
        Assert.Equal(20, past[0].GamesPlayed);
    }

    /// <summary>
    /// The Contracts roster describes TODAY. Folding it into a past season would put this
    /// year's signings onto last year's team.
    /// </summary>
    [Fact]
    public void APastSeasonShowsWhoPlayedThen_NotTodaysRoster()
    {
        OnRoster("RSC4", "Signed this year");
        Played("RSC1", "Played back then", "S26", 20, 11, 9);

        var past = StandingsRepository.TeamPlayers(_db, "S26", Team, Current);

        Assert.Equal("Played back then", Assert.Single(past).PlayerName);
    }

    [Fact]
    public void EachPlayerAppearsOnce_EvenThoughBothSourcesHoldThem()
    {
        OnRoster("RSC1", "Only once");
        Played("RSC1", "Only once", Current, 3, 2, 1);

        var squad = StandingsRepository.TeamPlayers(_db, Current, Team, Current);

        Assert.Single(squad);
        Assert.Equal(3, squad[0].GamesPlayed);
        Assert.Equal(0, squad[0].FromRoster);
    }

    [Fact]
    public void AnotherTeamsPlayersAreNotIncluded()
    {
        OnRoster("RSC1", "Mine");
        OnRoster("RSC8", "Theirs", team: "Krakens");
        Played("RSC8", "Theirs", Current, 3, 2, 1, team: "Krakens");

        var squad = StandingsRepository.TeamPlayers(_db, Current, Team, Current);

        Assert.Equal("Mine", Assert.Single(squad).PlayerName);
    }

    /// <summary>
    /// A player traded inside a tier has one stat line for the season, and the sheet names
    /// every team on it. Matching the team name exactly missed the line, so a traded player
    /// with 61 games showed as never having played.
    /// </summary>
    [Fact]
    public void ATradedPlayersStatsAreFound_UnderTheTeamListTheSheetGives()
    {
        OnRoster("RSC1", "parka");
        Played("RSC1", "parka", Current, 61, 39, 22, team: $"Forge Defenders / {Team}");

        var p = Assert.Single(StandingsRepository.TeamPlayers(_db, Current, Team, Current));

        Assert.Equal(61, p.GamesPlayed);
        Assert.Equal(0, p.FromRoster);
        // Kept as the sheet gave it, so the screen can say the line covers both teams.
        Assert.Equal($"Forge Defenders / {Team}", p.StatTeams);
    }


    /// <summary>IDR and RPV are set on a player's stat line and come back with the squad —
    /// each tier's own, for someone who played in two.</summary>
    [Fact]
    public void IdrAndRpvComeBackWithTheSquad_ForTheTierTheyWereEarnedIn()
    {
        OnRoster("RSC1", "Rated");
        OnRoster("RSC2", "Unrated");
        Played("RSC1", "Rated", Current, 30, 20, 10);
        Played("RSC2", "Unrated", Current, 30, 20, 10);
        // The same player's cameo in another tier, with different figures.
        _db.Execute(
            """
            INSERT INTO player_stats (rsc_id, season, season_num, tier_id, player_name, team, games_played, synced_at)
            VALUES ('RSC1', @Current, 27, 5, 'Rated', 'Elsewhere', 1, 'now');
            """, new { Current });

        using (var tx = _db.BeginTransaction())
        {
            var rated = PlayerStatsRepository.ApplyRatings(_db, tx, Current,
            [
                ("RSC1", 2, 71.9, 65.8, 59.6),
                ("RSC1", 5, 10.0, 12.0, 88.0),   // the cameo tier has its own SBV too
                ("RSC9", 2, 50.0, 50.0, 50.0),   // nobody we hold a stat line for
            ]);
            tx.Commit();
            Assert.Equal(2, rated);
        }

        var squad = StandingsRepository.TeamPlayers(_db, Current, Team, Current);

        var rated1 = squad.Single(p => p.PlayerName == "Rated");
        Assert.Equal((71.9, 65.8), (rated1.Idr, rated1.Rpv));
        // SBV is this tier's own, not the other tier's 88.
        Assert.Equal(59.6, rated1.Sbv);
        Assert.Null(squad.Single(p => p.PlayerName == "Unrated").Idr);
        Assert.Equal([Current], PlayerStatsRepository.SeasonsWithRatings(_db));
    }
    [Fact]
    public void TheTeamCanSitAnywhereInTheList()
    {
        OnRoster("RSC1", "First");
        OnRoster("RSC2", "Middle");
        OnRoster("RSC3", "Last");
        Played("RSC1", "First", Current, 10, 5, 5, team: $"{Team} / Krakens");
        Played("RSC2", "Middle", Current, 10, 5, 5, team: $"Krakens / {Team} / Hydras");
        Played("RSC3", "Last", Current, 10, 5, 5, team: $"Krakens / {Team}");

        var squad = StandingsRepository.TeamPlayers(_db, Current, Team, Current);

        Assert.All(squad, p => Assert.Equal(10, p.GamesPlayed));
    }

    /// <summary>Whole names only: a team is not found inside a longer team's name.</summary>
    [Fact]
    public void ATeamWhoseNameContainsThisOneIsNotAMatch()
    {
        OnRoster("RSC1", "Here");
        Played("RSC1", "Here", Current, 10, 5, 5, team: $"{Team} Reserves / Krakens");

        var p = Assert.Single(StandingsRepository.TeamPlayers(_db, Current, Team, Current));

        Assert.Null(p.GamesPlayed);
        Assert.Equal(1, p.FromRoster);
    }

    [Fact]
    public void APastSeasonsSquadIncludesSomeoneWhoWasTradedInOrOut()
    {
        Played("RSC1", "Stayed", "S26", 40, 20, 20);
        Played("RSC2", "Passed through", "S26", 30, 15, 15, team: $"Krakens / {Team}");

        var past = StandingsRepository.TeamPlayers(_db, "S26", Team, Current);

        Assert.Equal(["Stayed", "Passed through"], past.Select(p => p.PlayerName));
    }
}
