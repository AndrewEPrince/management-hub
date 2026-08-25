using System.Globalization;
using System.Text.RegularExpressions;

namespace GMHub.Core.Domain;

/// <summary>
/// Reads a season out of the names the league gives its spreadsheets.
///
/// The league names every sheet for the season it belongs to — "S27 RSC 3s Contracts", "S27 3s
/// Schedules", "Season 28 Future Draft Picks" — which makes the sheets themselves the authority
/// on what season it is. That matters because the alternative is a constant in the code that has
/// to be edited every year, and which is silently wrong for however long it takes someone to
/// notice.
///
/// Note the two spellings, and that they mean different things in context: the roster and
/// schedule sheets are named for the CURRENT season, while the futures sheet is named for the
/// NEXT one, because that is the season its picks are for.
/// </summary>
public static partial class SeasonNumber
{
    /// <summary>
    /// "S27" or "Season 27", anywhere in the title. Anchored to a word boundary so a sheet called
    /// "Tyrants of the Sea" does not read as season 27 off the back of some unrelated digits.
    /// </summary>
    [GeneratedRegex(@"\b(?:S|Season\s*)(\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    /// <summary>The season number named in a title, or null when it names none.</summary>
    public static int? FromTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;

        var match = Pattern().Match(title);
        return match.Success
            && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            && n > 0
                ? n
                : null;
    }

    /// <summary>"S27" — the form used as a key throughout the database.</summary>
    public static string Format(int season) => $"S{season}";

    /// <summary>The number in a stored season key: "S27" -> 27.</summary>
    public static int? Parse(string? season)
        => string.IsNullOrWhiteSpace(season)
            ? null
            : int.TryParse(season.Trim().TrimStart('S', 's'), out var n) ? n : null;

    /// <summary>
    /// Futures are always traded for the season after the current one, which is why the futures
    /// sheet is a season ahead of every other sheet.
    /// </summary>
    public static string Next(string season)
        => Parse(season) is { } n ? Format(n + 1) : season;
}
