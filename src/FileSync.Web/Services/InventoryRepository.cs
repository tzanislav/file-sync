using FileSync.Web.Contracts;
using FileSync.Web.Data;
using FileSync.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Services;

/// <summary>
/// Replaces one storage node's published inventory with a complete NAS scan snapshot.
/// </summary>
public sealed class InventoryRepository
{
    private readonly FileSyncDbContext _database;

    public InventoryRepository(FileSyncDbContext database)
    {
        _database = database;
    }

    /// <summary>
    /// Persists the snapshot as the current table of contents for its storage node.
    /// </summary>
    public async Task<InventoryPublishAcknowledgement> ReplaceSnapshotAsync(
        InventorySnapshotPublication snapshot,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
        var storageNode = await _database.StorageNodes.FindAsync([snapshot.StorageNodeId], cancellationToken);

        if (storageNode is null)
        {
            storageNode = new StorageNodeEntity
            {
                StorageNodeId = snapshot.StorageNodeId
            };
            _database.StorageNodes.Add(storageNode);
        }

        storageNode.LastInventoryScanUtc = snapshot.ScannedUtc.UtcDateTime;

        // An initial full scan is easiest to reason about as a complete replacement.
        // Incremental watcher updates will be added later without changing this public contract.
        var existingEntries = _database.FileEntries.Where(entry => entry.StorageNodeId == snapshot.StorageNodeId);
        _database.FileEntries.RemoveRange(existingEntries);
        _database.FileEntries.AddRange(snapshot.Entries.Select(entry => new FileEntryEntity
        {
            StorageNodeId = snapshot.StorageNodeId,
            RelativePath = entry.RelativePath,
            Name = entry.Name,
            IsDirectory = entry.IsDirectory,
            SizeBytes = entry.SizeBytes,
            LastModifiedUtc = entry.LastModifiedUtc.UtcDateTime,
            LastScannedUtc = snapshot.ScannedUtc.UtcDateTime,
            Exists = true
        }));

        await _database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new InventoryPublishAcknowledgement(
            snapshot.StorageNodeId,
            snapshot.Entries.Count,
            DateTimeOffset.UtcNow);
    }
}
