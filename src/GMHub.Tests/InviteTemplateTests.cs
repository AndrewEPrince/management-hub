using GMHub.Core.Domain;
using Xunit;

namespace GMHub.Tests;

public class InviteTemplateTests
{
    private static readonly InviteFacts Facts = new(
        Player: "flash.", Franchise: "Tyrants of the Sea", Prefix: "FSH", Gm: "dyl",
        Tier: "Premier", Team: "Krakens", DiscordInvite: "https://discord.gg/5ydfXApSa2");

    /// <summary>
    /// The league's own template, verbatim from the Draft Planner's Server Invitations tab.
    /// It has to render exactly as the sheet does, or a message pasted from there stops working.
    /// </summary>
    [Fact]
    public void Render_FillsTheLeaguesOwnTemplate()
    {
        const string template =
            "Congratulations, {player}! We've drafted you to {franchise}'s {tier} team, {team}!\n\n"
            + "Welcome to {franchise}! Our GM is {gm}.\n{discord invite}";

        var result = InviteTemplate.Render(template, Facts);

        Assert.Equal(
            "Congratulations, flash.! We've drafted you to Tyrants of the Sea's Premier team, Krakens!\n\n"
            + "Welcome to Tyrants of the Sea! Our GM is dyl.\nhttps://discord.gg/5ydfXApSa2",
            result);
    }

    /// <summary>
    /// Two words and a space. A tag pattern built around \w+ silently misses this one, and the
    /// invite link is the single most important thing in the message.
    /// </summary>
    [Fact]
    public void Render_HandlesTheTwoWordDiscordInviteTag()
        => Assert.Equal("join https://discord.gg/5ydfXApSa2",
            InviteTemplate.Render("join {discord invite}", Facts));

    [Fact]
    public void Render_ReplacesEveryOccurrenceOfATag()
        => Assert.Equal("Tyrants of the Sea / Tyrants of the Sea",
            InviteTemplate.Render("{franchise} / {franchise}", Facts));

    /// <summary>
    /// A missing fact leaves its tag visible rather than blanking it. An empty gap reads as a
    /// finished sentence and gets sent; a literal {team} does not.
    /// </summary>
    [Fact]
    public void Render_LeavesATagInPlaceWhenTheFactIsMissing()
    {
        var thin = Facts with { Team = null, DiscordInvite = "" };
        var result = InviteTemplate.Render("to {team} — {discord invite}", thin);

        Assert.Equal("to {team} — {discord invite}", result);
    }

    /// <summary>
    /// A substituted value that happens to contain braces must not be rescanned — otherwise a
    /// player whose name contains a tag could rewrite the rest of the message.
    /// </summary>
    [Fact]
    public void Render_DoesNotReprocessSubstitutedText()
    {
        var odd = Facts with { Player = "{gm}" };
        Assert.Equal("hi {gm} from dyl", InviteTemplate.Render("hi {player} from {gm}", odd));
    }

    [Fact]
    public void Render_OfNothingIsNothing()
    {
        Assert.Equal("", InviteTemplate.Render(null, Facts));
        Assert.Equal("", InviteTemplate.Render("", Facts));
    }

    [Fact]
    public void UnknownTags_ReportsTagsTheEngineCannotFill()
    {
        // {nick} is the one the league's own sheet marks "not supported".
        var unknown = InviteTemplate.UnknownTags("hi {player}, {nick} of {franchise}, {whatever}");

        Assert.Equal(["{nick}", "{whatever}"], unknown);
    }

    [Fact]
    public void UnknownTags_AcceptsEveryTagTheEngineAdvertises()
    {
        var all = string.Join(" ", InviteTemplate.Tags.Select(t => t.Tag));
        Assert.Empty(InviteTemplate.UnknownTags(all));
    }

    [Fact]
    public void UnknownTags_IgnoresOrdinaryBraces()
        => Assert.Empty(InviteTemplate.UnknownTags("nothing tag-shaped here"));

    /// <summary>Every advertised tag must actually be substituted, or it is advertised in error.</summary>
    [Fact]
    public void EveryAdvertisedTag_IsActuallyFilled()
    {
        var template = string.Join(" | ", InviteTemplate.Tags.Select(t => t.Tag));
        var result = InviteTemplate.Render(template, Facts);

        Assert.DoesNotContain("{", result);
        Assert.DoesNotContain("}", result);
    }
}
