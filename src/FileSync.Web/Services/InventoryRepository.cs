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

        // A reconciliation scan is a complete replacement. Watcher updates are applied separately below.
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

    /// <summary>
    /// Applies one filesystem watcher change to the current table of contents.
    /// </summary>
    public async Task<InventoryChangeAcknowledgement> ApplyChangeAsync(
        InventoryChangePublication change,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
        var appliedEntryCount = change.ChangeKind switch
        {
            InventoryChangeKind.Upsert => await UpsertAsync(change, cancellationToken),
            InventoryChangeKind.Delete => await MarkDeletedAsync(change, cancellationToken),
            InventoryChangeKind.Rename => await RenameAsync(change, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(change.ChangeKind), change.ChangeKind, "Unknown inventory change kind.")
        };

        await _database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new InventoryChangeAcknowledgement(
            change.StorageNodeId,
            change.ChangeKind,
            appliedEntryCount,
            DateTimeOffset.UtcNow);
    }

    private async Task<int> UpsertAsync(InventoryChangePublication change, CancellationToken cancellationToken)
    {
        var entry = change.Entry
            ?? throw new InvalidOperationException("An inventory upsert requires a current file entry.");
        var storageNode = await GetOrCreateStorageNodeAsync(change.StorageNodeId, cancellationToken);
        var fileEntry = await _database.FileEntries.SingleOrDefaultAsync(
            candidate => candidate.StorageNodeId == change.StorageNodeId && candidate.RelativePath == change.RelativePath,
            cancellationToken);

        if (fileEntry is null)
        {
            fileEntry = new FileEntryEntity
            {
                StorageNodeId = change.StorageNodeId,
                RelativePath = change.RelativePath
            };
            _database.FileEntries.Add(fileEntry);
        }

        ApplyEntryValues(fileEntry, entry, change.OccurredUtc);
        storageNode.LastInventoryScanUtc = change.OccurredUtc.UtcDateTime;
        return 1;
    }

    private async Task<int> MarkDeletedAsync(InventoryChangePublication change, CancellationToken cancellationToken)
    {
        var deletedPathPrefix = $"{change.RelativePath}/";
        var affectedEntries = await _database.FileEntries
            .Where(candidate => candidate.StorageNodeId == change.StorageNodeId &&
                (candidate.RelativePath == change.RelativePath || candidate.RelativePath.StartsWith(deletedPathPrefix)))
            .ToListAsync(cancellationToken);

        foreach (var affectedEntry in affectedEntries)
        {
            affectedEntry.Exists = false;
            affectedEntry.LastScannedUtc = change.OccurredUtc.UtcDateTime;
        }

        return affectedEntries.Count;
    }

    private async Task<int> RenameAsync(InventoryChangePublication change, CancellationToken cancellationToken)
    {
        var entry = change.Entry
            ?? throw new InvalidOperationException("An inventory rename requires the renamed entry's current details.");
        var previousRelativePath = change.PreviousRelativePath
            ?? throw new InvalidOperationException("An inventory rename requires the previous relative path.");
        var storageNode = await GetOrCreateStorageNodeAsync(change.StorageNodeId, cancellationToken);
        var previousPathPrefix = $"{previousRelativePath}/";
        var movedEntries = await _database.FileEntries
            .Where(candidate => candidate.StorageNodeId == change.StorageNodeId &&
                (candidate.RelativePath == previousRelativePath || candidate.RelativePath.StartsWith(previousPathPrefix)))
            .ToListAsync(cancellationToken);

        var renamedRoot = movedEntries.SingleOrDefault(candidate => candidate.RelativePath == previousRelativePath);

        if (renamedRoot is null)
        {
            renamedRoot = new FileEntryEntity
            {
                StorageNodeId = change.StorageNodeId,
                RelativePath = change.RelativePath
            };
            _database.FileEntries.Add(renamedRoot);
            movedEntries.Add(renamedRoot);
        }

        foreach (var movedEntry in movedEntries)
        {
            if (movedEntry == renamedRoot)
            {
                movedEntry.RelativePath = change.RelativePath;
                ApplyEntryValues(movedEntry, entry, change.OccurredUtc);
                continue;
            }

            var pathSuffix = movedEntry.RelativePath[previousRelativePath.Length..];
            movedEntry.RelativePath = $"{change.RelativePath}{pathSuffix}";
            movedEntry.Exists = true;
            movedEntry.LastScannedUtc = change.OccurredUtc.UtcDateTime;
        }

        storageNode.LastInventoryScanUtc = change.OccurredUtc.UtcDateTime;
        return movedEntries.Count;
    }

    private async Task<StorageNodeEntity> GetOrCreateStorageNodeAsync(
        string storageNodeId,
        CancellationToken cancellationToken)
    {
        var storageNode = await _database.StorageNodes.FindAsync([storageNodeId], cancellationToken);

        if (storageNode is not null)
        {
            return storageNode;
        }

        storageNode = new StorageNodeEntity
        {
            StorageNodeId = storageNodeId
        };
        _database.StorageNodes.Add(storageNode);
        return storageNode;
    }

    private static void ApplyEntryValues(
        FileEntryEntity target,
        InventoryFileEntry source,
        DateTimeOffset occurredUtc)
    {
        target.Name = source.Name;
        target.IsDirectory = source.IsDirectory;
        target.SizeBytes = source.SizeBytes;
        target.LastModifiedUtc = source.LastModifiedUtc.UtcDateTime;
        target.LastScannedUtc = occurredUtc.UtcDateTime;
        target.Exists = true;
    }
}
