using Google.Apis.Drive.v3;

namespace GMHub.Sync;

public sealed class GoogleDriveFolderClient(DriveService drive) : IFolderClient
{
    /// <summary>
    /// Lists every spreadsheet in a folder. Pass a folder id to read it directly; pass a
    /// spreadsheet id and the folder is derived from that file's parent — which only works
    /// when the folder itself is shared, not just the file.
    /// </summary>
    public async Task<IReadOnlyList<FolderSheet>> ListSiblingSpreadsheetsAsync(
        string folderOrSpreadsheetId, CancellationToken ct = default)
    {
        var folderId = await ResolveFolderIdAsync(folderOrSpreadsheetId, ct).ConfigureAwait(false);
        if (folderId is null) return [];

        var results = new List<FolderSheet>();
        string? pageToken = null;
        do
        {
            var list = drive.Files.List();
            list.Q = $"'{folderId}' in parents and mimeType = 'application/vnd.google-apps.spreadsheet' and trashed = false";
            list.Fields = "nextPageToken, files(id, name)";
            list.PageSize = 200;
            list.SupportsAllDrives = true;
            list.IncludeItemsFromAllDrives = true;
            list.PageToken = pageToken;

            var page = await list.ExecuteAsync(ct).ConfigureAwait(false);
            foreach (var f in page.Files ?? [])
                results.Add(new FolderSheet(f.Id, f.Name));
            pageToken = page.NextPageToken;
        } while (!string.IsNullOrEmpty(pageToken));

        return results;
    }

    private async Task<string?> ResolveFolderIdAsync(string id, CancellationToken ct)
    {
        var get = drive.Files.Get(id);
        get.Fields = "id, mimeType, parents";
        get.SupportsAllDrives = true;
        var file = await get.ExecuteAsync(ct).ConfigureAwait(false);

        if (file.MimeType == "application/vnd.google-apps.folder") return file.Id;

        // A file shared directly (rather than via its folder) reports no visible parent,
        // so there is no folder to enumerate.
        return file.Parents?.FirstOrDefault();
    }
}
