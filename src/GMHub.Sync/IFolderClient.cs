namespace GMHub.Sync;

public sealed record FolderSheet(string SpreadsheetId, string Title);

/// <summary>
/// Discovers the other spreadsheets sitting alongside a known one. Used for the season
/// RPV/SBV sheets: they live together in one Drive folder, and a new season appears as a
/// new sheet there rather than as a new configured ID.
/// </summary>
public interface IFolderClient
{
    Task<IReadOnlyList<FolderSheet>> ListSiblingSpreadsheetsAsync(string knownSpreadsheetId, CancellationToken ct = default);
}
