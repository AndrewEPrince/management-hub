using System.Globalization;
using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

/// <param name="Conference">Null on tiers that run as a single block (Legend, Amateur).</param>
/// <param name="MatchDayNum">Sortable position across the season; preseason days sort before day 1.</param>
public sealed record Fixture(
    string Tier, int? TierNum, string? Conference,
    string MatchDay, int? MatchDayNum, bool IsPreseason,
    DateOnly? PlayedOn, string Team, string Opponent);

/// <summary>
/// Reads the league's season schedule sheet — one tab per tier.
///
/// The layout is an OPPONENT GRID, not a fixture list. A header row names the teams across the
/// columns; every row under it is one match day, and each cell holds the opponent of the team
/// whose column it sits in, with the date at the end of the row:
///
///     Playoffs    | Aces         | Team Bumps | Orochi | …      ← header: who each column is
///     Match Day 1 | Battle Mast. | Reapers    | …      | 9/9    ← each cell: that team's opponent
///
/// So one row yields one fixture PER TEAM, and each fixture appears twice — once from each side.
/// Both directions are kept: the season view is always asked "what does THIS team play", and
/// storing both makes that a single indexed lookup rather than an OR across two columns.
///
/// A tier can run as two blocks on one tab (Solar and Lunar conferences), each with its own header
/// row, so a tab is parsed as a sequence of blocks rather than one grid.
/// </summary>
public static class SeasonScheduleMapper
{
    /// <summary>
    /// The label marking a header row. The sheet writes it in the row's label column at both ends
    /// of the team names.
    ///
    /// This is a LABEL match, not a row number — every tab puts its header on a different row (6,
    /// 7 or 8, then again around 30-34 for the second conference), so counting rows would break on
    /// the first tier that gained a line of explanatory text.
    /// </summary>
    private const string HeaderLabel = "Playoffs";

    /// <summary>
    /// Columns 0-1 are labels; the team columns start at 2. Column 0 carries an occasional
    /// cross-reference ("MD3") and column 1 the match-day name.
    /// </summary>
    private const int LabelColumns = 2;

    /// <summary>
    /// Parses one tier tab.
    /// </summary>
    /// <param name="tabName">The tab's name, which is the tier's name.</param>
    /// <returns>
    /// Empty when the tab is not a fixture grid at all. The sheet carries working tabs alongside
    /// the tier ones (Preseason, Planning, Imports); rather than hardcoding which tabs to read — a
    /// list that goes stale the moment a tier is added — a tab qualifies by having a header row
    /// with teams and dated rows under it.
    /// </returns>
    public static (IReadOnlyList<Fixture> Fixtures, IReadOnlyList<string> Warnings) Parse(
        string tabName, IReadOnlyList<IReadOnlyList<string>> grid)
    {
        var fixtures = new List<Fixture>();
        var warnings = new List<string>();

        var tier = tabName.Trim();
        int? tierNum = Tiers.TryParse(tier, out var parsed) ? (int)parsed : null;

        // Every team named anywhere on this tab, gathered before parsing any fixtures.
        //
        // This is what separates an opponent from a label. The grid is full of cells that are not
        // teams — division headings ("Cloud Division"), playoff stages ("Wild-Card (9:45 PM ET) /
        // Quarterfinals"), explanatory notes — and reading those positionally invents fixtures
        // against things that do not exist. Requiring an opponent to be a team the sheet itself
        // names elsewhere rejects all of them without a list of special cases to maintain.
        //
        // It must span the whole tab, not just one block: preseason crosses the conferences, so a
        // Solar team's opponent is often only named in the Lunar header.
        var headers = HeaderRows(grid).ToList();
        var known = new HashSet<string>(
            headers.SelectMany(h => TeamColumns(grid[h])).Select(t => t.Team),
            StringComparer.OrdinalIgnoreCase);

        if (known.Count == 0) return ([], []);

        // Ordering runs across the tab so the two conference blocks interleave rather than the
        // second restarting at 1.
        var seenDays = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var headerIndex in headers)
        {
            var teams = TeamColumns(grid[headerIndex]);
            if (teams.Count == 0) continue;

            ReadBlock(grid, headerIndex + 1, teams, known, tier, tierNum,
                ConferenceAbove(grid, headerIndex), seenDays, fixtures, warnings);
        }

        Reciprocate(fixtures, warnings, tier);
        return (fixtures, warnings);
    }

    /// <summary>
    /// Fills in a fixture stated from only one side.
    ///
    /// The grid names each match twice — once in each team's column — so a blank cell leaves the
    /// match recorded for one team and missing for the other, and that team's schedule then has a
    /// hole in it. This is NOT inventing a fixture: the sheet states the pairing, just once instead
    /// of twice, and storing both directions is what this mapper does with every other row.
    ///
    /// It still warns, because a blank cell in the source is worth knowing about, and it refuses
    /// to act when the other team already has a match that day — that would be a contradiction
    /// rather than an omission, and guessing between two stated fixtures is not repair.
    /// </summary>
    private static void Reciprocate(List<Fixture> fixtures, List<string> warnings, string tier)
    {
        var stated = new HashSet<string>(
            fixtures.Select(f => $"{f.MatchDay}|{f.Team}|{f.Opponent}"), StringComparer.OrdinalIgnoreCase);
        var busy = new HashSet<string>(
            fixtures.Select(f => $"{f.MatchDay}|{f.Team}"), StringComparer.OrdinalIgnoreCase);

        foreach (var f in fixtures.ToList())
        {
            if (stated.Contains($"{f.MatchDay}|{f.Opponent}|{f.Team}")) continue;
            if (busy.Contains($"{f.MatchDay}|{f.Opponent}")) continue;

            warnings.Add(
                $"{tier}: {f.Opponent}'s cell for \"{f.MatchDay}\" is blank — "
                + $"taking the fixture from {f.Team}'s side.");

            fixtures.Add(f with { Team = f.Opponent, Opponent = f.Team });
            stated.Add($"{f.MatchDay}|{f.Opponent}|{f.Team}");
            busy.Add($"{f.MatchDay}|{f.Opponent}");
        }
    }

    /// <summary>Reads match-day rows until the block ends.</summary>
    private static void ReadBlock(
        IReadOnlyList<IReadOnlyList<string>> grid, int start,
        IReadOnlyList<(int Column, string Team)> teams,
        HashSet<string> known,
        string tier, int? tierNum, string? conference,
        Dictionary<string, int> seenDays,
        List<Fixture> fixtures, List<string> warnings)
    {
        for (var i = start; i < grid.Count; i++)
        {
            var line = grid[i];

            // The next header starts the second conference; a wholly blank row is the gap the
            // sheet leaves between blocks. Either one ends this block.
            if (IsHeader(line)) return;
            if (line.All(c => c.Trim().Length == 0)) return;

            var label = Label(line);
            if (label is null) continue;

            var date = TrailingDate(line);
            var isPreseason = label.Contains("preseason", StringComparison.OrdinalIgnoreCase);

            var recognised = 0;
            var filled = 0;

            foreach (var (column, team) in teams)
            {
                if (column >= line.Count) continue;
                var opponent = line[column].Trim();
                if (opponent.Length == 0) continue;
                filled++;

                // Not a team: a division heading, a playoff stage, a note. Not a fixture.
                if (!known.Contains(opponent)) continue;

                // A team cannot play itself. In the game log this turned out to be a real data
                // entry error, so it is surfaced rather than silently dropped.
                if (opponent.Equals(team, StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add($"{tier}: {team} is scheduled against itself on \"{label}\" (line {i + 1}).");
                    continue;
                }

                recognised++;
                fixtures.Add(new Fixture(
                    tier, tierNum, conference, label, DayNumber(label, seenDays), isPreseason,
                    date, team, opponent));
            }

            // A row that named no teams at all is a label or a playoff placeholder — expected, and
            // not worth a warning. A row that named SOME is a real match day with a hole in it,
            // which produces a schedule that looks complete while quietly missing fixtures.
            if (recognised > 0 && recognised < teams.Count)
                warnings.Add(
                    $"{tier}: \"{label}\" (line {i + 1}) gave {recognised} of {teams.Count} teams an opponent"
                    + (filled > recognised ? $" ({filled - recognised} cell(s) not a known team)" : ""));
        }
    }

    private static IEnumerable<int> HeaderRows(IReadOnlyList<IReadOnlyList<string>> grid)
    {
        for (var i = 0; i < grid.Count; i++)
            if (IsHeader(grid[i])) yield return i;
    }

    private static bool IsHeader(IReadOnlyList<string> line)
        => line.Take(LabelColumns).Any(c => c.Trim().Equals(HeaderLabel, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The team names on a header row, with the column each sits in.
    ///
    /// Blank columns separate divisions and the label repeats at both ends; both are dropped. The
    /// column INDEX is kept rather than the position, because rows below align by column and not
    /// by "nth non-empty cell".
    /// </summary>
    private static List<(int Column, string Team)> TeamColumns(IReadOnlyList<string> header)
    {
        var teams = new List<(int, string)>();
        for (var c = LabelColumns; c < header.Count; c++)
        {
            var value = header[c].Trim();
            if (value.Length == 0) continue;
            if (value.Equals(HeaderLabel, StringComparison.OrdinalIgnoreCase)) continue;
            teams.Add((c, value));
        }
        return teams;
    }

    /// <summary>
    /// Which conference this block belongs to, read from the rows above its header.
    ///
    /// The sheet repeats each row's label at BOTH ends of the row, and some of those labels are
    /// themselves schedule rules ending in the same word — "In Conference", "Out of Conference".
    /// Those describe who a team plays, not which conference this block is, so a cell repeating
    /// its own row's label is skipped and the search continues upward to the real name.
    /// </summary>
    private static string? ConferenceAbove(IReadOnlyList<IReadOnlyList<string>> grid, int headerIndex)
    {
        for (var i = headerIndex - 1; i >= 0 && i >= headerIndex - 6; i--)
        {
            var line = grid[i];
            var rowLabel = Label(line);

            for (var c = LabelColumns; c < line.Count; c++)
            {
                var value = line[c].Trim();
                if (!value.EndsWith(" Conference", StringComparison.OrdinalIgnoreCase)) continue;
                if (rowLabel is not null && value.Equals(rowLabel, StringComparison.OrdinalIgnoreCase))
                    continue;   // the row's own label, mirrored at the far end
                return value;
            }
        }
        return null;
    }

    /// <summary>The row's match-day label — the last non-empty cell in the label columns.</summary>
    private static string? Label(IReadOnlyList<string> line)
    {
        for (var c = Math.Min(LabelColumns, line.Count) - 1; c >= 0; c--)
        {
            var value = line[c].Trim();
            if (value.Length > 0) return value;
        }
        return null;
    }

    /// <summary>
    /// A sortable position for a match day. Preseason days sort ahead of the regular season, and
    /// anything unrecognised keeps its first-seen order so playoff rows land at the end.
    /// </summary>
    private static int? DayNumber(string label, Dictionary<string, int> seen)
    {
        if (seen.TryGetValue(label, out var already)) return already;

        var digits = new string(label.Where(char.IsAsciiDigit).ToArray());
        var n = digits.Length > 0 && int.TryParse(digits, out var d) ? d : 0;

        var value = label.Contains("preseason", StringComparison.OrdinalIgnoreCase)
            ? n - 100                          // before Match Day 1, in their own order
            : n > 0 ? n : 1000 + seen.Count;   // playoff rows, in the order the sheet lists them

        seen[label] = value;
        return value;
    }

    /// <summary>The date at the end of a fixture row, if there is one.</summary>
    private static DateOnly? TrailingDate(IReadOnlyList<string> line)
    {
        for (var c = line.Count - 1; c >= 0; c--)
        {
            var value = line[c].Trim();
            if (value.Length == 0) continue;

            return DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                || DateOnly.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out d)
                    ? d
                    : null;   // the last cell is an opponent, not a date
        }
        return null;
    }
}
