using System.Reflection;
using Microsoft.Data.Sqlite;

namespace GMHub.Data;

/// <summary>
/// Applies embedded Migrations/NNNN_*.sql scripts in order, tracked via PRAGMA user_version.
/// Migration files are numbered so applying is just "run every script above the current version."
/// </summary>
public static class DbInitializer
{
    public static void Initialize(string connectionString)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        var currentVersion = GetUserVersion(connection);
        foreach (var (version, sql) in LoadMigrations().Where(m => m.Version > currentVersion))
        {
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
            SetUserVersion(connection, transaction, version);
            transaction.Commit();
        }
    }

    private static int GetUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void SetUserVersion(SqliteConnection connection, SqliteTransaction transaction, int version)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
    }

    private static IEnumerable<(int Version, string Sql)> LoadMigrations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceNames = assembly.GetManifestResourceNames()
            .Where(n => n.Contains("Migrations") && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal);

        foreach (var name in resourceNames)
        {
            var fileName = name.Split('.').Reverse().Skip(1).First(); // "...Migrations.0001_initial.sql" -> "0001_initial"
            var versionDigits = new string(fileName.TakeWhile(char.IsDigit).ToArray());
            var version = int.Parse(versionDigits);

            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            yield return (version, reader.ReadToEnd());
        }
    }
}
