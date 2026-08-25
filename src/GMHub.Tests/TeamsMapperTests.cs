using GMHub.Core.Domain;
using GMHub.Sync.Mappers;
using Xunit;

namespace GMHub.Tests;

public class TeamsMapperTests
{
    // Verbatim from a live Teams tab read (Contracts/Tier Maker spreadsheet) captured mid-session.
    private static readonly string[][] Grid =
    [
        ["Team", "Franchise", "Tier", "Tier Cap", "Used", "Cap Remaining"],
        ["Pixel Picassos", "Art Club", "Elite", "6005", "2985", "3020"],
        ["Mosaic Maestros", "Art Club", "Veteran", "5625", "1390", "4235"],
        ["Hue Heroes", "Art Club", "Rival", "5215", "1260", "3955"],
        ["Chromatic Chaos", "Art Club", "Challenger", "4785", "3530", "1255"],
        ["Prism Proteges", "Art Club", "Prospect", "4305", "3210", "1095"],
        ["Gallery Guild", "Art Club", "Contender", "3785", "", "3785"],
        ["Sketch Squad", "Art Club", "Amateur", "3280", "", "3280"],
        ["Black Widows", "Buggin Out", "Elite", "6005", "5975", "30"],
        ["Luna Moths", "Buggin Out", "Veteran", "5625", "5605", "20"],
    ];

    [Fact]
    public void Parse_ReadsEveryTeamWithNoWarnings()
    {
        var (teams, warnings) = TeamsMapper.Parse(Grid);

        Assert.Empty(warnings);
        Assert.Equal(9, teams.Count);
        Assert.Contains(teams, t => t.TeamName == "Pixel Picassos" && t.FranchiseName == "Art Club" && t.Tier == Tier.Elite);
    }

    [Fact]
    public void TierCap_IsSharedAcrossFranchisesInTheSameTier()
    {
        // Confirms the finding that drove the "RosterHub is a single franchise's own
        // dashboard" conclusion: every Elite team shares the same tier-wide cap.
        var (teams, _) = TeamsMapper.Parse(Grid);
        var eliteCaps = teams.Where(t => t.Tier == Tier.Elite).Select(t => t.TierCap).Distinct().ToList();

        Assert.Single(eliteCaps);
        Assert.Equal(6005.0, eliteCaps[0]);
    }

    [Fact]
    public void CapRemaining_FallsBackToTierCapMinusUsed_WhenBlank()
    {
        var (teams, _) = TeamsMapper.Parse(Grid);
        var gallery = teams.Single(t => t.TeamName == "Gallery Guild");

        Assert.Equal(0.0, gallery.Used);
        Assert.Equal(3785.0, gallery.CapRemaining);
    }

    [Fact]
    public void FindMyFranchiseTier_ResolvesTheRightTeamForRosterHubAttribution()
    {
        var (teams, _) = TeamsMapper.Parse(Grid);

        // This is exactly how the sync orchestrator resolves a RosterHub roster_entry's
        // team_id: (own franchise name, tier) -> the one Teams-tab row that matches.
        var myEliteTeam = teams.SingleOrDefault(t => t.FranchiseName == "Art Club" && t.Tier == Tier.Elite);

        Assert.NotNull(myEliteTeam);
        Assert.Equal("Pixel Picassos", myEliteTeam!.TeamName);
    }
}
