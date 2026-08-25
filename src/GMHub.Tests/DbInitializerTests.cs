using Dapper;
using GMHub.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GMHub.Tests;

public class DbInitializerTests
{
    [Fact]
    public void Initialize_CreatesSchemaAndSeedsTiers()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gmhub_test_{Guid.NewGuid():N}.db");
        try
        {
            var fileConnectionString = $"Data Source={tempFile}";
            DbInitializer.Initialize(fileConnectionString);

            using var connection = new SqliteConnection(fileConnectionString);
            connection.Open();

            var tierCount = connection.ExecuteScalar<int>("SELECT COUNT(*) FROM tiers;");
            Assert.Equal(10, tierCount);

            var legend = connection.QuerySingle<(int tier_id, string name, int rank_order)>(
                "SELECT tier_id, name, rank_order FROM tiers WHERE name = 'Legend';");
            Assert.Equal(0, legend.tier_id);

            // Asserting "advanced past 0" rather than a literal count, so adding a
            // migration doesn't require editing this test.
            var userVersion = connection.ExecuteScalar<int>("PRAGMA user_version;");
            Assert.True(userVersion > 0, "migrations did not run");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void Initialize_IsIdempotent()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gmhub_test_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={tempFile}";
        try
        {
            DbInitializer.Initialize(connectionString);
            DbInitializer.Initialize(connectionString); // must not re-run 0001 and duplicate-insert tiers

            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            Assert.Equal(10, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM tiers;"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(tempFile);
        }
    }
}
