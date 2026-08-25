using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public static class SettingsRepository
{
    public static string? Get(SqliteConnection connection, string key)
        => connection.QuerySingleOrDefault<string?>("SELECT value FROM app_settings WHERE key = @key;", new { key });

    public static void Set(SqliteConnection connection, string key, string value)
    {
        connection.Execute(
            """
            INSERT INTO app_settings (key, value) VALUES (@key, @value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """,
            new { key, value });
    }

    /// <summary>
    /// Stamps a key with the current UTC time. Opens its own connection because it's called
    /// from a background sync, where borrowing the caller's connection would mean sharing
    /// one across threads.
    /// </summary>
    public static void SetNow(string connectionString, string key)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        Set(connection, key, DateTime.UtcNow.ToString("O"));
    }
}
