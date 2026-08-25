using System.Text;
using System.Text.RegularExpressions;
using GMHub.Core.Domain;

namespace GMHub.Sync.Mappers;

/// <summary>One future pick changing hands, as recorded by a single row of the log.</summary>
/// <param name="OriginGm">The GM the pick originally belongs to — futures are named by
/// originator, not by whoever currently holds them.</param>
/// <param name="ReceivingGm">Who ends up with it after this transaction.</param>
/// <param name="Verified">The sheet's own TRUE/FALSE flag. Unverified rows haven't been
/// ratified by the trade committee yet.</param>
public sealed record FutureTransfer(
    Tier Tier, int Round, string OriginGm, string ReceivingGm,
    bool Verified, int SheetRow, string RawText);

/// <summary>
/// Reads the league's S28 futures spreadsheet, which is a TRANSACTION LOG rather than an
/// ownership table: one row per trade, with the pick written as free text by whoever filed
/// it ("Heimfari's S28 3rd Round Challenger").
///
/// This is not the same thing as the Draft Layout's "Futures" tab — that one records the
/// PREVIOUS season's futures as they resolved into the current draft, so it is history, not
/// tradeable inventory. Reading it as inventory shows GMs trades they made a season ago.
///
/// Because the pick text is hand-typed, every part of it varies: "S28" / "Season 28" /
/// "s28 future", "3rd Round" / "Round 4", straight and curly apostrophes, a possessive that
/// is sometimes missing entirely, and tier names in any casing. Rather than demand one
/// format, this anchors on the season token and works outwards.
/// </summary>
public static class FuturesLogMapper
{
    // "S28", "s 28", "Season 28" — the anchor that separates the owner's name from the
    // pick's description.
    private static readonly Regex SeasonRx =
        new(@"\b(?:s|season)\s*(\d{1,3})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "3rd Round", "4 round", "Round 4", "Round #4".
    private static readonly Regex RoundBeforeRx =
        new(@"\b(\d{1,2})\s*(?:st|nd|rd|th)?\s+round\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RoundAfterRx =
        new(@"\bround\s*#?\s*(\d{1,2})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Apostrophes people actually type, straight and both curly directions.</summary>
    private const string Apostrophes = "'’‘ʼ´`";

    public static (IReadOnlyList<FutureTransfer> Transfers, IReadOnlyList<string> Warnings) Parse(
        IReadOnlyList<IReadOnlyList<string>> grid, int expectedSeason)
    {
        var warnings = new List<string>();
        var transfers = new List<FutureTransfer>();
        if (grid.Count < 2) return (transfers, warnings);

        var header = grid[0];
        var verifiedCol = FindContaining(header, "verified");
        var gmACol = FindContaining(header, "gm (a)") ?? FindContaining(header, "gm a");
        var gmBCol = FindContaining(header, "gm (b)") ?? FindContaining(header, "gm b");
        var receivedCol = FindContaining(header, "pick received");
        var lostCol = FindContaining(header, "pick lost");

        if (gmACol is null || gmBCol is null || (receivedCol is null && lostCol is null))
        {
            warnings.Add(
                "Futures log: could not find the GM (A) / GM (B) / Pick Received / Pick Lost columns "
                + $"(header: {string.Join(" | ", header.Take(8))}) — no futures trades were read.");
            return (transfers, warnings);
        }

        for (var row = 1; row < grid.Count; row++)
        {
            var line = grid[row];
            var gmA = Cell(line, gmACol.Value);
            var gmB = Cell(line, gmBCol.Value);
            if (gmA.Length == 0 && gmB.Length == 0) continue;

            var verified = IsTrue(verifiedCol is null ? "TRUE" : Cell(line, verifiedCol.Value));

            // A "received" pick lands with GM A; a "lost" one lands with GM B. One cell can
            // hold several picks, one per line, when a trade moved more than one.
            foreach (var (col, receiver) in new[] { (receivedCol, gmA), (lostCol, gmB) })
            {
                if (col is null) continue;
                foreach (var text in Cell(line, col.Value).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var pick = text.Trim();
                    if (pick.Length == 0) continue;

                    if (receiver.Length == 0)
                    {
                        warnings.Add($"Futures log row {row + 1}: \"{pick}\" has no GM to receive it — skipped.");
                        continue;
                    }

                    if (!TryParsePick(pick, out var tier, out var round, out var originGm, out var season, out var why))
                    {
                        warnings.Add($"Futures log row {row + 1}: could not read \"{pick}\" ({why}) — skipped.");
                        continue;
                    }

                    if (season is not null && season != expectedSeason)
                    {
                        warnings.Add(
                            $"Futures log row {row + 1}: \"{pick}\" is for S{season}, not S{expectedSeason} — skipped.");
                        continue;
                    }

                    transfers.Add(new FutureTransfer(tier, round, originGm, receiver, verified, row + 1, pick));
                }
            }
        }

        return (transfers, warnings);
    }

    /// <summary>
    /// Pulls tier, round and the originating GM out of one hand-typed pick description.
    /// The season token is the anchor: everything before it is the owner's name, everything
    /// after it describes the pick.
    /// </summary>
    public static bool TryParsePick(
        string text, out Tier tier, out int round, out string originGm, out int? season, out string problem)
    {
        tier = default;
        round = 0;
        originGm = "";
        season = null;
        problem = "";

        if (!TryFindTier(text, out tier))
        {
            problem = "no tier name in it";
            return false;
        }

        var roundMatch = RoundBeforeRx.Match(text);
        if (!roundMatch.Success) roundMatch = RoundAfterRx.Match(text);
        if (!roundMatch.Success)
        {
            problem = "no round in it";
            return false;
        }
        round = int.Parse(roundMatch.Groups[1].Value);

        var seasonMatch = SeasonRx.Match(text);
        if (seasonMatch.Success) season = int.Parse(seasonMatch.Groups[1].Value);

        // Prefer the season token as the split point; fall back to the possessive when the
        // filer left the season out.
        var cut = seasonMatch.Success ? seasonMatch.Index : LastApostropheBefore(text, roundMatch.Index);
        if (cut <= 0)
        {
            problem = "no owner name before the pick";
            return false;
        }

        originGm = StripPossessive(text[..cut]);
        if (originGm.Length == 0)
        {
            problem = "no owner name before the pick";
            return false;
        }

        return true;
    }

    /// <summary>Any tier name appearing as a whole word, whatever the casing.</summary>
    private static bool TryFindTier(string text, out Tier tier)
    {
        foreach (var candidate in Tiers.Ordered)
        {
            var name = candidate.ToString();
            var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            while (at >= 0)
            {
                var beforeOk = at == 0 || !char.IsLetter(text[at - 1]);
                var after = at + name.Length;
                var afterOk = after >= text.Length || !char.IsLetter(text[after]);
                if (beforeOk && afterOk)
                {
                    tier = candidate;
                    return true;
                }
                at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase);
            }
        }
        tier = default;
        return false;
    }

    private static int LastApostropheBefore(string text, int limit)
    {
        for (var i = Math.Min(limit, text.Length) - 1; i >= 0; i--)
            if (Apostrophes.Contains(text[i])) return i;
        return -1;
    }

    /// <summary>Turns "Heimfari's", "pythagorjags’" or a bare "Gama The Dwarf" into a name.</summary>
    private static string StripPossessive(string s)
    {
        var t = s.Trim();
        // Drop a trailing "s" that belongs to the possessive, then the apostrophe itself.
        if (t.Length > 0 && (t[^1] == 's' || t[^1] == 'S')
            && t.Length > 1 && Apostrophes.Contains(t[^2]))
            t = t[..^2];
        else if (t.Length > 0 && Apostrophes.Contains(t[^1]))
            t = t[..^1];
        return t.Trim();
    }

    private static int? FindContaining(IReadOnlyList<string> header, string needle)
    {
        for (var i = 0; i < header.Count; i++)
            if (header[i].Trim().Contains(needle, StringComparison.OrdinalIgnoreCase)) return i;
        return null;
    }

    private static string Cell(IReadOnlyList<string> row, int col)
        => col < row.Count ? row[col].Trim() : string.Empty;

    private static bool IsTrue(string s)
        => s.Trim().Equals("TRUE", StringComparison.OrdinalIgnoreCase)
        || s.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase)
        || s.Trim() == "1";

    /// <summary>
    /// Matches a hand-typed GM name against the league's roster of GMs. Filers write
    /// "ArcFives" for "x ARC Fives x", "meondisplay" for "MeOnDisplay", "Poop Soup" for
    /// "PoupSoup", so exact matching alone loses real trades. Widening is deliberately
    /// staged, and every stage insists on a UNIQUE answer — an ambiguous name is reported
    /// rather than guessed at.
    /// </summary>
    public static string? ResolveGm(string typed, IReadOnlyCollection<string> knownGms)
    {
        var needle = Normalise(typed);
        if (needle.Length == 0) return null;

        var exact = knownGms.Where(g => Normalise(g) == needle).ToList();
        if (exact.Count == 1) return exact[0];

        // Only for names long enough that containment means something.
        if (needle.Length >= 4)
        {
            var contains = knownGms
                .Where(g => { var n = Normalise(g); return n.Contains(needle) || needle.Contains(n); })
                .ToList();
            if (contains.Count == 1) return contains[0];
        }

        var near = knownGms.Where(g => Distance(Normalise(g), needle) <= 2).ToList();
        return near.Count == 1 ? near[0] : null;
    }

    private static string Normalise(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>Levenshtein distance, for catching a typo or a doubled letter.</summary>
    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2) return int.MaxValue;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[b.Length];
    }
}
