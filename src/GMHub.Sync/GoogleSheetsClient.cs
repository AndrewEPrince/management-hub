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
}
