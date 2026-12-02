namespace GMHub.Data.Repositories;

/// <summary>
/// What a scout's number is worth, given how that scout usually rates.
///
/// Scouts use the scale differently. One hands out 3s and 4s and almost never goes higher, so
/// a 9 from them is remarkable; another gives 8s to nearly everyone, so their 9 is ordinary.
/// Averaging the two 9s as equals throws that away.
///
/// So each rating is first restated as "how far from this scout's own usual, measured in this
/// scout's own spread" — and then placed back onto the scale everyone shares, using the
/// average and spread of all ratings in that category. The result reads like a rating, but a
/// stingy scout's 9 lands above 9 and a generous scout's 9 lands below it.
///
/// Three properties follow from doing it that way, and the tests hold each in place:
///   * It can leave the scale. A rating far outside a scout's habit may come out above 10 or
///     below 1. That is the point, not an error, so nothing is clamped.
///   * A lone scout is unaffected. With one scout, "their usual" and "everyone's usual" are
///     the same thing, so every rating comes back exactly as typed.
///   * It starts immediately. There is no waiting period: as soon as a scout's ratings in a
///     category differ from one another there is a usual and a spread to measure against, and
///     their numbers are adjusted. With very few ratings that habit is a rough guess and the
///     adjustment swings widely; it settles as they rate more. That trade was chosen on
///     purpose, in favour of the adjustment being on from the first session.
///
/// Tendencies are per category: someone can be harsh on defence and generous on personality.
/// Nothing here is stored. It is recomputed from the raw ratings every time, so it sharpens by
/// itself as a scout rates more players.
/// </summary>
public sealed class ScoutTendencies
{
    private readonly Dictionary<(string Scout, int Category), (double Mean, double Spread)> _scouts = [];
    private readonly Dictionary<int, (double Mean, double Spread)> _everyone = [];

    public ScoutTendencies(IEnumerable<ScoutSheet> sheets, int categories)
    {
        var all = sheets.ToList();
        for (var c = 0; c < categories; c++)
        {
            var category = c;
            var rated = all.Where(s => s.Ratings[category] is not null)
                .Select(s => (s.Scout, Value: (double)s.Ratings[category]!.Value))
                .ToList();
            if (rated.Count == 0) continue;

            _everyone[category] = Measure(rated.Select(r => r.Value));
            // Only where there is something to adjust WITH: a scout whose ratings here are all
            // the same number (which includes a scout with a single rating) has no spread, and
            // neither does a category where everyone's ratings are identical.
            if (_everyone[category].Spread == 0) continue;
            foreach (var scout in rated.GroupBy(r => r.Scout))
            {
                var own = Measure(scout.Select(r => r.Value));
                if (own.Spread > 0) _scouts[(scout.Key, category)] = own;
            }
        }
    }

    /// <summary>True once at least one scout has enough history for any adjusting to happen.</summary>
    public bool Any => _scouts.Count > 0;

    /// <summary>The scouts whose ratings are currently being adjusted in at least one category.</summary>
    public IReadOnlyCollection<string> AdjustedScouts => _scouts.Keys.Select(k => k.Scout).Distinct().ToList();

    /// <summary>What <paramref name="rating"/> from this scout counts as in this category.</summary>
    public double Adjust(string scout, int category, double rating)
    {
        // A scout who has given the same number every time has no spread to measure against:
        // every rating is "exactly their usual", and there is no telling how unusual a
        // different one would be. They are not in the table, so their numbers are left as
        // typed rather than divided by zero.
        if (!_scouts.TryGetValue((scout, category), out var own)) return rating;
        var everyone = _everyone[category];

        return everyone.Mean + (rating - own.Mean) / own.Spread * everyone.Spread;
    }

    private static (double Mean, double Spread) Measure(IEnumerable<double> values)
    {
        var list = values.ToList();
        var mean = list.Average();
        return (mean, Math.Sqrt(list.Sum(v => (v - mean) * (v - mean)) / list.Count));
    }
}
