using GMHub.Sync;

namespace GMHub.Tests;

public sealed class FakeSheetsClient : ISheetsClient
{
    private readonly Dictionary<(string SpreadsheetId, string Range), IReadOnlyList<IReadOnlyList<string>>> _data = new();

    public FakeSheetsClient With(string spreadsheetId, string range, IReadOnlyList<IReadOnlyList<string>> grid)
    {
        _data[(spreadsheetId, range)] = grid;
        return this;
    }

    private readonly Dictionary<string, string> _titles = new();

    public FakeSheetsClient WithTitle(string spreadsheetId, string title)
    {
        _titles[spreadsheetId] = title;
        return this;
    }

    /// <summary>Every spreadsheet actually read, in order — lets a test assert that a sync
    /// skipped work rather than only that the end state looks right.</summary>
    public List<string> Reads { get; } = [];

    /// <summary>
    /// The same reads, but "id!range". Two datasets share one season spreadsheet, and each
    /// skips independently, so "was this sheet touched" is too coarse a question — a test
    /// needs to ask which TAB was re-read.
    /// </summary>
    public List<string> ReadKeys { get; } = [];

    public Task<IReadOnlyList<IReadOnlyList<string>>> GetValuesAsync(string spreadsheetId, string range, CancellationToken ct = default)
    {
        Reads.Add(spreadsheetId);
        ReadKeys.Add($"{spreadsheetId}!{range}");
        return Task.FromResult(_data.TryGetValue((spreadsheetId, range), out var grid)
            ? grid
            : throw new KeyNotFoundException($"No fake data registered for {spreadsheetId}!{range}"));
    }

    public Task<string?> GetTitleAsync(string spreadsheetId, CancellationToken ct = default)
        => Task.FromResult(_titles.TryGetValue(spreadsheetId, out var title) ? title : null);

    private readonly Dictionary<string, IReadOnlyList<string>> _tabs = new();

    public FakeSheetsClient WithTabs(string spreadsheetId, params string[] tabs)
    {
        _tabs[spreadsheetId] = tabs;
        return this;
    }

    /// <summary>
    /// Empty for a spreadsheet no test registered tabs for. A sync step that lists tabs then reads
    /// each one must cope with a sheet that has none, and returning empty exercises that rather
    /// than throwing a test-only exception that hides it.
    /// </summary>
    public Task<IReadOnlyList<string>> GetTabNamesAsync(string spreadsheetId, CancellationToken ct = default)
    {
        Reads.Add(spreadsheetId);
        return Task.FromResult(_tabs.TryGetValue(spreadsheetId, out var tabs) ? tabs : []);
    }
}
