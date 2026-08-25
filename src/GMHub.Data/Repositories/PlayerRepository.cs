using Dapper;
using Microsoft.Data.Sqlite;

namespace GMHub.Data.Repositories;

public static class PlayerRepository
{
    public static int Upsert(SqliteConnection connection, SqliteTransaction transaction, string displayName)
    {
        return connection.QuerySingle<int>(
            """
            INSERT INTO players (display_name) VALUES (@name)
            ON CONFLICT(display_name) DO UPDATE SET display_name = excluded.display_name
            RETURNING player_id;
            """,
            new { name = displayName },
            transaction);
    }
}
