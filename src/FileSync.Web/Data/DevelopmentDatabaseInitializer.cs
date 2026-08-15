using Microsoft.EntityFrameworkCore;
using System.Data;

namespace FileSync.Web.Data;

/// <summary>
/// Initializes the lightweight SQLite development database used before formal migrations are introduced.
/// </summary>
public static class DevelopmentDatabaseInitializer
{
    /// <summary>
    /// Creates a new schema or adds the FileRequests table to a database created by an earlier prototype.
    /// </summary>
    public static async Task InitializeAsync(FileSyncDbContext database, CancellationToken cancellationToken = default)
    {
        await database.Database.EnsureCreatedAsync(cancellationToken);

        // EnsureCreated does not update an existing SQLite database. Keep this explicit development bridge
        // small and visible until migrations replace it in a later persistence-focused slice.
        await database.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "FileRequests" (
                "RequestId" TEXT NOT NULL CONSTRAINT "PK_FileRequests" PRIMARY KEY,
                "StorageNodeId" TEXT NOT NULL,
                "RelativePath" TEXT NOT NULL,
                "FileName" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "RequestedUtc" TEXT NOT NULL,
                "AcceptedUtc" TEXT NULL,
                "QueuedUtc" TEXT NULL,
                "UploadStartedUtc" TEXT NULL,
                "CompletedUtc" TEXT NULL,
                "BytesTransferred" INTEGER NULL,
                "TotalBytes" INTEGER NULL,
                "ConnectorJobId" TEXT NULL,
                "ObjectKey" TEXT NULL,
                "DeliveryUrl" TEXT NULL,
                "SourceSizeBytes" INTEGER NULL,
                "SourceLastModifiedUtc" TEXT NULL,
                "FailureMessage" TEXT NULL,
                CONSTRAINT "FK_FileRequests_StorageNodes_StorageNodeId"
                    FOREIGN KEY ("StorageNodeId") REFERENCES "StorageNodes" ("StorageNodeId") ON DELETE CASCADE
            );
            """, cancellationToken);

        await EnsureColumnExistsAsync(database, "UploadStartedUtc", cancellationToken);
        await EnsureColumnExistsAsync(database, "CompletedUtc", cancellationToken);
        await EnsureColumnExistsAsync(database, "BytesTransferred", cancellationToken);
        await EnsureColumnExistsAsync(database, "TotalBytes", cancellationToken);
        await EnsureColumnExistsAsync(database, "ObjectKey", cancellationToken);
        await EnsureColumnExistsAsync(database, "DeliveryUrl", cancellationToken);
        await EnsureColumnExistsAsync(database, "SourceSizeBytes", cancellationToken);
        await EnsureColumnExistsAsync(database, "SourceLastModifiedUtc", cancellationToken);
        await database.Database.ExecuteSqlRawAsync("""
            CREATE INDEX IF NOT EXISTS "IX_FileRequests_StorageNodeId_RequestedUtc"
            ON "FileRequests" ("StorageNodeId", "RequestedUtc");
            """, cancellationToken);
    }

    private static async Task EnsureColumnExistsAsync(
        FileSyncDbContext database,
        string columnName,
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
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(\"FileRequests\");";

            using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                var nameColumnIndex = reader.GetOrdinal("name");

                while (await reader.ReadAsync(cancellationToken))
                {
                    if (string.Equals(reader.GetString(nameColumnIndex), columnName, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
            }
        }
        finally
        {
            if (shouldCloseConnection)
            {
                await connection.CloseAsync();
            }
        }

        var addColumnSql = columnName switch
        {
            "UploadStartedUtc" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"UploadStartedUtc\" TEXT NULL;",
            "CompletedUtc" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"CompletedUtc\" TEXT NULL;",
            "BytesTransferred" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"BytesTransferred\" INTEGER NULL;",
            "TotalBytes" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"TotalBytes\" INTEGER NULL;",
            "ObjectKey" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"ObjectKey\" TEXT NULL;",
            "DeliveryUrl" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"DeliveryUrl\" TEXT NULL;",
            "SourceSizeBytes" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"SourceSizeBytes\" INTEGER NULL;",
            "SourceLastModifiedUtc" => "ALTER TABLE \"FileRequests\" ADD COLUMN \"SourceLastModifiedUtc\" TEXT NULL;",
            _ => throw new ArgumentOutOfRangeException(nameof(columnName), columnName, "Unknown development database column.")
        };

        await database.Database.ExecuteSqlRawAsync(addColumnSql, cancellationToken);
    }
}
