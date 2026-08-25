using Google.Apis.Sheets.v4;

namespace GMHub.Sync;

public sealed class GoogleSheetsClient(SheetsService service) : ISheetsClient
{
    public async Task<IReadOnlyList<IReadOnlyList<string>>> GetValuesAsync(string spreadsheetId, string range, CancellationToken ct = default)
    {
        var request = service.Spreadsheets.Values.Get(spreadsheetId, range);
        var response = await request.ExecuteAsync(ct).ConfigureAwait(false);

        return (response.Values ?? [])
            .Select(row => (IReadOnlyList<string>)row.Select(cell => cell?.ToString() ?? string.Empty).ToList())
            .ToList();
    }

    public async Task<string?> GetTitleAsync(string spreadsheetId, CancellationToken ct = default)
    {
        var request = service.Spreadsheets.Get(spreadsheetId);
        request.Fields = "properties.title";
        var response = await request.ExecuteAsync(ct).ConfigureAwait(false);
        return response.Properties?.Title;
    }

    public async Task<IReadOnlyList<string>> GetTabNamesAsync(string spreadsheetId, CancellationToken ct = default)
    {
        var request = service.Spreadsheets.Get(spreadsheetId);
        // Names only — the grid itself is fetched per tab afterwards, and asking for it here
        // would pull the whole spreadsheet down twice.
        request.Fields = "sheets.properties.title";
        var response = await request.ExecuteAsync(ct).ConfigureAwait(false);

        return (response.Sheets ?? [])
            .Select(s => s.Properties?.Title)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t!)
            .ToList();
    }
}
