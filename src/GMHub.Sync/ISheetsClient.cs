namespace GMHub.Sync;

public interface ISheetsClient
{
    Task<IReadOnlyList<IReadOnlyList<string>>> GetValuesAsync(string spreadsheetId, string range, CancellationToken ct = default);

    /// <summary>The spreadsheet's title — used to derive which season a historical
    /// dataset (e.g. "RSC S26 RPV") actually describes.</summary>
    Task<string?> GetTitleAsync(string spreadsheetId, CancellationToken ct = default);

    /// <summary>
    /// The names of every tab, in sheet order.
    ///
    /// Needed where the tabs themselves are the data rather than a fixed set to look up — the
    /// season schedule has one tab per tier, and hardcoding that list would go stale the next time
    /// the league adds a tier, which it has already done once.
    /// </summary>
    Task<IReadOnlyList<string>> GetTabNamesAsync(string spreadsheetId, CancellationToken ct = default);
}
