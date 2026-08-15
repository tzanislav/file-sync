using System.Data;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Data;

/// <summary>
/// Applies EF migrations for new development databases and detects databases created by the former EnsureCreated bridge.
/// </summary>
public static class DevelopmentDatabaseInitializer
{
    /// <summary>
    /// Initializes a new database with migrations. A legacy database is left intact until an explicit development rebuild.
    /// </summary>
    /// <returns><see langword="true"/> when a legacy database requires an explicit rebuild.</returns>
    public static async Task<bool> InitializeAsync(FileSyncDbContext database, CancellationToken cancellationToken = default)
    {
        var hasFilesTable = await TableExistsAsync(database, "Files", cancellationToken);
        var hasMigrationHistoryTable = await TableExistsAsync(database, "__EFMigrationsHistory", cancellationToken);

        if (hasFilesTable && !hasMigrationHistoryTable)
        {
            return true;
        }

        await database.Database.MigrateAsync(cancellationToken);
        return false;
    }

    private static async Task<bool> TableExistsAsync(
        FileSyncDbContext database,
        string tableName,
        CancellationToken cancellationToken)
    {
        var connection = database.Database.GetDbConnection();
        var shouldCloseConnection = connection.State != ConnectionState.Open;

        if (shouldCloseConnection)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT EXISTS (SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $tableName);";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$tableName";
            parameter.Value = tableName;
            command.Parameters.Add(parameter);

            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken)) != 0;
        }
        finally
        {
            if (shouldCloseConnection)
            {
                await connection.CloseAsync();
            }
        }
    }
}
