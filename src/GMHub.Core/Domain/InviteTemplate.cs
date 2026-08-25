namespace GMHub.Core.Domain;

/// <param name="Player">The drafted player's name.</param>
/// <param name="Team">Your team in that tier — not the franchise.</param>
public sealed record InviteFacts(
    string? Player, string? Franchise, string? Prefix, string? Gm,
    string? Tier, string? Team, string? DiscordInvite);

/// <summary>
/// Fills a draft-day welcome message from its {tags}.
///
/// The tag vocabulary is the league's own, taken from the Draft Planner's Server Invitations
/// tab so a message written there pastes in here unchanged — including the two-word
/// {discord invite}, which a naive \w+ pattern would miss.
/// </summary>
public static class InviteTemplate
{
    /// <summary>What each tag resolves to, in the order the sheet lists them.</summary>
    public static IReadOnlyList<(string Tag, string Describes)> Tags =>
    [
        ("{player}", "the drafted player"),
        ("{franchise}", "your franchise"),
        ("{prefix}", "franchise prefix"),
        ("{gm}", "general manager"),
        ("{tier}", "the tier they were drafted into"),
        ("{team}", "your team in that tier"),
        ("{discord invite}", "your server invite link"),
    ];

    /// <remarks>
    /// ONE pass, not a sequence of string replacements. Replacing tag by tag rescans text that
    /// has already been substituted, so a value containing something tag-shaped gets expanded
    /// again — a player named "{gm}" would come out as the GM's name. A single regex pass finds
    /// every tag in the ORIGINAL text and never looks at what it wrote.
    /// </remarks>
    public static string Render(string? template, InviteFacts facts)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;

        return TagPattern.Replace(template, m =>
        {
            var value = m.Value.ToLowerInvariant() switch
            {
                "{player}" => facts.Player,
                "{franchise}" => facts.Franchise,
                "{prefix}" => facts.Prefix,
                "{gm}" => facts.Gm,
                "{tier}" => facts.Tier,
                "{team}" => facts.Team,
                "{discord invite}" => facts.DiscordInvite,
                _ => null,
            };
            // A blank fact leaves the tag visible: an empty gap reads as a finished sentence and
            // gets sent, whereas a literal {team} is obviously unfinished.
            return string.IsNullOrWhiteSpace(value) ? m.Value : value;
        });
    }

    private static readonly System.Text.RegularExpressions.Regex TagPattern = new(
        @"\{(?:player|franchise|prefix|gm|tier|team|discord invite)\}",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase
        | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Tags in the template that this template engine does not know. Reported rather than left
    /// in place silently: an unfilled {nick} pasted into Discord reads as a broken message, and
    /// the league's own sheet already carries one it marks "not supported".
    /// </summary>
    public static IReadOnlyList<string> UnknownTags(string? template)
    {
        if (string.IsNullOrEmpty(template)) return [];
        var known = Tags.Select(t => t.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return System.Text.RegularExpressions.Regex
            .Matches(template, @"\{[^{}]{1,40}\}")
            .Select(m => m.Value)
            .Where(t => !known.Contains(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

}
