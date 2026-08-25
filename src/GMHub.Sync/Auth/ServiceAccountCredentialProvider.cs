using Google.Apis.Auth.OAuth2;
using Google.Apis.Drive.v3;
using Google.Apis.Sheets.v4;
using Google.Apis.Services;

namespace GMHub.Sync.Auth;

/// <summary>
/// Builds Google API clients from a service-account key — no browser consent, no expiry,
/// unlike an interactive OAuth client. Drive scope is needed to discover sibling season
/// sheets in the same folder as a known sheet.
/// </summary>
public static class ServiceAccountCredentialProvider
{
    private static readonly string[] Scopes =
    [
        SheetsService.Scope.SpreadsheetsReadonly,
        DriveService.Scope.DriveReadonly
    ];

    public static SheetsService CreateSheetsService(string serviceAccountKeyPath, string applicationName = "GM Hub")
        => new(new BaseClientService.Initializer
        {
            HttpClientInitializer = Credential(serviceAccountKeyPath),
            ApplicationName = applicationName
        });

    public static DriveService CreateDriveService(string serviceAccountKeyPath, string applicationName = "GM Hub")
        => new(new BaseClientService.Initializer
        {
            HttpClientInitializer = Credential(serviceAccountKeyPath),
            ApplicationName = applicationName
        });

    private static GoogleCredential Credential(string serviceAccountKeyPath)
    {
        using var stream = File.OpenRead(serviceAccountKeyPath);
        return GoogleCredential.FromStream(stream).CreateScoped(Scopes);
    }
}
