using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public static class FranchiseRepository
{
    /// <summary>Upserts by franchise_name — the stable league identity. GM name/prefix are
    /// only overwritten when a non-null value is supplied, so a later sync that doesn't
    /// carry GM info (e.g. Teams tab) never blanks out what the Franchises tab already set.</summary>
    public static int Upsert(SqliteConnection connection, SqliteTransaction transaction, string franchiseName, string? gmDisplayName = null, string? prefix = null)
    {
        return connection.QuerySingle<int>(
            """
            INSERT INTO franchises (franchise_name, gm_display_name, prefix) VALUES (@franchiseName, @gmDisplayName, @prefix)
            ON CONFLICT(franchise_name) DO UPDATE SET
                gm_display_name = COALESCE(excluded.gm_display_name, franchises.gm_display_name),
                prefix = COALESCE(excluded.prefix, franchises.prefix)
            RETURNING franchise_id;
            """,
            new { franchiseName, gmDisplayName, prefix },
            transaction);
    }

    /// <summary>Builds a GM-display-name -> franchise_id lookup, for sheet columns that
    /// identify a franchise by its GM rather than by franchise name.</summary>
    public static IReadOnlyDictionary<string, int> BuildGmNameLookup(SqliteConnection connection, SqliteTransaction transaction)
    {
        var rows = connection.Query<(string GmDisplayName, int FranchiseId)>(
            "SELECT gm_display_name, franchise_id FROM franchises WHERE gm_display_name IS NOT NULL;",
            transaction: transaction);
        return rows
            .GroupBy(r => r.GmDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FranchiseId, StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyDictionary<string, int> BuildFranchiseNameLookup(SqliteConnection connection, SqliteTransaction transaction)
    {
        var rows = connection.Query<(string FranchiseName, int FranchiseId)>(
            "SELECT franchise_name, franchise_id FROM franchises;", transaction: transaction);
        return rows.ToDictionary(r => r.FranchiseName, r => r.FranchiseId, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Prefix -> franchise_id (e.g. "COS" -> The Cosmos). Prefixes are short, so
    /// callers should prefer a GM or franchise name match and use this only as a fallback.</summary>
    public static IReadOnlyDictionary<string, int> BuildPrefixLookup(SqliteConnection connection, SqliteTransaction transaction)
    {
        var rows = connection.Query<(string Prefix, int FranchiseId)>(
            "SELECT prefix, franchise_id FROM franchises WHERE prefix IS NOT NULL AND TRIM(prefix) <> '';",
            transaction: transaction);
        return rows
            .GroupBy(r => r.Prefix, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().FranchiseId, StringComparer.OrdinalIgnoreCase);
    }
}
