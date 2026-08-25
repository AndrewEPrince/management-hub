namespace GMHub.Sync;

public interface ISheetsClient
{
    Task<IReadOnlyList<IReadOnlyList<string>>> GetValuesAsync(string spreadsheetId, string range, CancellationToken ct = default);

    /// <summary>The spreadsheet's title — used to derive which season a historical
    /// dataset (e.g. "RSC S26 RPV") actually describes.</summary>
    Task<string?> GetTitleAsync(string spreadsheetId, CancellationToken ct = default);
}
