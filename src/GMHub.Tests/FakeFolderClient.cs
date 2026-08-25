using GMHub.Sync;

namespace GMHub.Tests;

public sealed class FakeFolderClient(params FolderSheet[] sheets) : IFolderClient
{
    public Task<IReadOnlyList<FolderSheet>> ListSiblingSpreadsheetsAsync(
        string knownSpreadsheetId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<FolderSheet>>(sheets);
}
