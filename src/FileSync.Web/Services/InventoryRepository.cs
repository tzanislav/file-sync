using FileSync.Web.Contracts;
using FileSync.Web.Data;
using FileSync.Web.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Services;

/// <summary>
/// Persists bounded full-scan batches and watcher changes in the published inventory.
/// </summary>
public sealed class InventoryRepository
{
    private const int MaximumScanBatchEntryCount = 500;
    private readonly FileSyncDbContext _database;
    private readonly InventoryWriteGate _writeGate;

    public InventoryRepository(FileSyncDbContext database, InventoryWriteGate writeGate)
    {
        _database = database;
        _writeGate = writeGate;
    }

    /// <summary>
    /// Starts a durable scan session. An unfinished earlier session is abandoned without reconciling missing files.
    /// </summary>
    public async Task<InventoryScanStartedAcknowledgement> StartScanAsync(
        InventoryScanStartPublication publication,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(publication.StorageNodeId))
        {
            throw new ArgumentException("A scan start requires a storage node ID.", nameof(publication));
        }

        using var writeLease = await _writeGate.EnterAsync(cancellationToken);
        await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
        var storageNode = await GetOrCreateStorageNodeAsync(publication.StorageNodeId, cancellationToken);
        var nowUtc = DateTime.UtcNow;
        var activeScans = await _database.InventoryScans
            .Where(scan => scan.StorageNodeId == publication.StorageNodeId && scan.State == InventoryScanState.InProgress)
            .ToListAsync(cancellationToken);

        foreach (var activeScan in activeScans)
        {
            activeScan.State = InventoryScanState.Abandoned;
            activeScan.LastUpdatedUtc = nowUtc;
        }

        var scan = new InventoryScanEntity
        {
            StorageNodeId = storageNode.StorageNodeId,
            State = InventoryScanState.InProgress,
            StartedUtc = publication.StartedUtc.UtcDateTime,
            LastUpdatedUtc = nowUtc
        };
        _database.InventoryScans.Add(scan);
        await _database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new InventoryScanStartedAcknowledgement(
            scan.StorageNodeId,
            scan.ScanId,
            new DateTimeOffset(scan.StartedUtc, TimeSpan.Zero));
    }

    /// <summary>
    /// Applies one ordered scan batch. Retrying a previously acknowledged batch is safe and idempotent.
    /// </summary>
    public async Task<InventoryScanBatchAcknowledgement> PublishScanBatchAsync(
        InventoryScanBatchPublication publication,
        CancellationToken cancellationToken)
    {
        ValidateBatch(publication);

        using var writeLease = await _writeGate.EnterAsync(cancellationToken);
        await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
        var scan = await GetScanAsync(publication.StorageNodeId, publication.ScanId, cancellationToken);

        if (publication.BatchNumber <= scan.LastAppliedBatchNumber)
        {
            await transaction.CommitAsync(cancellationToken);
            return ToBatchAcknowledgement(scan, publication.BatchNumber);
        }

        if (publication.BatchNumber != scan.LastAppliedBatchNumber + 1)
        {
            throw new InvalidOperationException(
                $"Scan {scan.ScanId} expected batch {scan.LastAppliedBatchNumber + 1}, but received batch {publication.BatchNumber}.");
        }

        var relativePaths = publication.Entries.Select(entry => entry.RelativePath).ToArray();
        var existingEntries = await _database.FileEntries
            .Where(entry => entry.StorageNodeId == publication.StorageNodeId && relativePaths.Contains(entry.RelativePath))
            .ToDictionaryAsync(entry => entry.RelativePath, StringComparer.Ordinal, cancellationToken);

        foreach (var sourceEntry in publication.Entries)
        {
            if (!existingEntries.TryGetValue(sourceEntry.RelativePath, out var targetEntry))
            {
                targetEntry = new FileEntryEntity
                {
                    StorageNodeId = publication.StorageNodeId,
                    RelativePath = sourceEntry.RelativePath
                };
                _database.FileEntries.Add(targetEntry);
            }

            ApplyEntryValues(targetEntry, sourceEntry, scan.StartedUtc, scan.ScanId);
        }

        scan.LastAppliedBatchNumber = publication.BatchNumber;
        scan.PublishedEntryCount += publication.Entries.Count;
        scan.LastUpdatedUtc = DateTime.UtcNow;
        await _database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ToBatchAcknowledgement(scan, publication.BatchNumber);
    }

    /// <summary>
    /// Completes a scan and marks only records that were not seen by that completed generation as deleted.
    /// </summary>
    public async Task<InventoryScanCompletedAcknowledgement> CompleteScanAsync(
        InventoryScanCompletionPublication publication,
        CancellationToken cancellationToken)
    {
        using var writeLease = await _writeGate.EnterAsync(cancellationToken);
        await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
        var scan = await _database.InventoryScans.SingleOrDefaultAsync(
            candidate => candidate.StorageNodeId == publication.StorageNodeId && candidate.ScanId == publication.ScanId,
            cancellationToken) ?? throw new InvalidOperationException("The inventory scan session was not found.");

        if (scan.State == InventoryScanState.Completed)
        {
            await transaction.CommitAsync(cancellationToken);
            return ToCompletionAcknowledgement(scan);
        }

        if (scan.State != InventoryScanState.InProgress)
        {
            throw new InvalidOperationException($"The inventory scan session is {scan.State} and cannot be completed.");
        }

        // A watcher update after the scan began is newer than the scan's observation and must win.
        var markedDeletedEntryCount = await _database.FileEntries
            .Where(entry =>
                entry.StorageNodeId == publication.StorageNodeId &&
                entry.Exists &&
                entry.LastSeenScanId != scan.ScanId &&
                entry.LastScannedUtc <= scan.StartedUtc)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entry => entry.Exists, false)
                .SetProperty(entry => entry.LastScannedUtc, publication.CompletedUtc.UtcDateTime), cancellationToken);

        var storageNode = await _database.StorageNodes.FindAsync([publication.StorageNodeId], cancellationToken)
            ?? throw new InvalidOperationException("The inventory scan storage node was not found.");
        storageNode.LastInventoryScanUtc = publication.CompletedUtc.UtcDateTime;
        scan.State = InventoryScanState.Completed;
        scan.CompletedUtc = publication.CompletedUtc.UtcDateTime;
        scan.LastUpdatedUtc = DateTime.UtcNow;
        scan.MarkedDeletedEntryCount = markedDeletedEntryCount;
        await _database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ToCompletionAcknowledgement(scan);
    }

    /// <summary>
    /// Clears one node's current catalog before the connector publishes a replacement full scan.
    /// Download-request history is intentionally retained because it is independent of catalog rows.
    /// </summary>
    public async Task<InventoryCatalogReplacementAcknowledgement> ReplaceCatalogAsync(
        InventoryCatalogReplacementRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.StorageNodeId))
        {
            throw new ArgumentException("A catalog replacement requires a storage node ID.", nameof(request));
        }

        using var writeLease = await _writeGate.EnterAsync(cancellationToken);
        await using var transaction = await _database.Database.BeginTransactionAsync(cancellationToken);
        var storageNode = await GetOrCreateStorageNodeAsync(request.StorageNodeId, cancellationToken);
        var activeScans = await _database.InventoryScans
            .Where(scan => scan.StorageNodeId == request.StorageNodeId && scan.State == InventoryScanState.InProgress)
            .ToListAsync(cancellationToken);

        foreach (var activeScan in activeScans)
        {
            activeScan.State = InventoryScanState.Abandoned;
            activeScan.LastUpdatedUtc = DateTime.UtcNow;
        }

        var deletedEntryCount = await _database.FileEntries
            .Where(entry => entry.StorageNodeId == request.StorageNodeId)
            .ExecuteDeleteAsync(cancellationToken);

        storageNode.LastInventoryScanUtc = request.RequestedUtc.UtcDateTime;
        await _database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new InventoryCatalogReplacementAcknowledgement(
            request.StorageNodeId,
            deletedEntryCount,
            activeScans.Count,
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Applies one filesystem watcher change to the current table of contents.
    /// </summary>
    public async Task<InventoryChangeAcknowledgement> ApplyChangeAsync(
        InventoryChangePublication change,
        CancellationToken cancellationToken)
    {
        using var writeLease = await _writeGate.EnterAsync(cancellationToken);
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

        return new InventoryChangeAcknowledgement(change.StorageNodeId, change.ChangeKind, appliedEntryCount, DateTimeOffset.UtcNow);
    }

    private async Task<InventoryScanEntity> GetScanAsync(string storageNodeId, long scanId, CancellationToken cancellationToken)
    {
        var scan = await _database.InventoryScans.SingleOrDefaultAsync(
            candidate => candidate.StorageNodeId == storageNodeId && candidate.ScanId == scanId,
            cancellationToken) ?? throw new InvalidOperationException("The inventory scan session was not found.");

        if (scan.State != InventoryScanState.InProgress)
        {
            throw new InvalidOperationException($"The inventory scan session is {scan.State} and cannot accept batches.");
        }

        return scan;
    }

    private async Task<int> UpsertAsync(InventoryChangePublication change, CancellationToken cancellationToken)
    {
        var entry = change.Entry ?? throw new InvalidOperationException("An inventory upsert requires a current file entry.");
        var storageNode = await GetOrCreateStorageNodeAsync(change.StorageNodeId, cancellationToken);
        var fileEntry = await _database.FileEntries.SingleOrDefaultAsync(
            candidate => candidate.StorageNodeId == change.StorageNodeId && candidate.RelativePath == change.RelativePath,
            cancellationToken);

        if (fileEntry is null)
        {
            fileEntry = new FileEntryEntity { StorageNodeId = change.StorageNodeId, RelativePath = change.RelativePath };
            _database.FileEntries.Add(fileEntry);
        }

        ApplyEntryValues(fileEntry, entry, change.OccurredUtc.UtcDateTime, null);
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
        var entry = change.Entry ?? throw new InvalidOperationException("An inventory rename requires the renamed entry's current details.");
        var previousRelativePath = change.PreviousRelativePath ?? throw new InvalidOperationException("An inventory rename requires the previous relative path.");
        var storageNode = await GetOrCreateStorageNodeAsync(change.StorageNodeId, cancellationToken);
        var previousPathPrefix = $"{previousRelativePath}/";
        var destinationPathPrefix = $"{change.RelativePath}/";

        if (!string.Equals(previousRelativePath, change.RelativePath, StringComparison.Ordinal) &&
            (change.RelativePath.StartsWith(previousPathPrefix, StringComparison.Ordinal) ||
             previousRelativePath.StartsWith(destinationPathPrefix, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("An inventory rename cannot use a source or destination inside the other path's hierarchy.");
        }

        var movedEntries = await _database.FileEntries
            .Where(candidate => candidate.StorageNodeId == change.StorageNodeId &&
                (candidate.RelativePath == previousRelativePath || candidate.RelativePath.StartsWith(previousPathPrefix)))
            .ToListAsync(cancellationToken);
        var destinationEntries = await _database.FileEntries
            .Where(candidate => candidate.StorageNodeId == change.StorageNodeId &&
                (candidate.RelativePath == change.RelativePath || candidate.RelativePath.StartsWith(destinationPathPrefix)))
            .ToDictionaryAsync(candidate => candidate.RelativePath, StringComparer.Ordinal, cancellationToken);
        var renamedRoot = movedEntries.SingleOrDefault(candidate => candidate.RelativePath == previousRelativePath);
        var occurredUtc = change.OccurredUtc.UtcDateTime;

        if (renamedRoot is null)
        {
            // A duplicate or delayed watcher rename may arrive after an earlier operation
            // already moved the row. Upsert the destination instead of inserting its key again.
            if (!destinationEntries.TryGetValue(change.RelativePath, out renamedRoot))
            {
                renamedRoot = new FileEntryEntity { StorageNodeId = change.StorageNodeId, RelativePath = change.RelativePath };
                _database.FileEntries.Add(renamedRoot);
            }

            ApplyEntryValues(renamedRoot, entry, occurredUtc, null);

            // An orphaned source descendant cannot be safely remapped without its root.
            // It is no longer present at the old path, and the next scan will reconcile any
            // destination descendants that were not part of this idempotent replay.
            foreach (var orphanedSourceEntry in movedEntries)
            {
                MarkEntryDeleted(orphanedSourceEntry, occurredUtc);
            }

            storageNode.LastInventoryScanUtc = occurredUtc;
            return Math.Max(1, movedEntries.Count);
        }

        foreach (var movedEntry in movedEntries)
        {
            var destinationRelativePath = movedEntry == renamedRoot
                ? change.RelativePath
                : $"{change.RelativePath}{movedEntry.RelativePath[previousRelativePath.Length..]}";

            if (destinationEntries.TryGetValue(destinationRelativePath, out var destinationEntry) &&
                !ReferenceEquals(destinationEntry, movedEntry))
            {
                // A scan or an earlier watcher event already owns the destination key.
                // Merge into that row and retire the old source row rather than attempting
                // to move two rows onto the same unique (StorageNodeId, RelativePath) key.
                if (movedEntry == renamedRoot)
                {
                    ApplyEntryValues(destinationEntry, entry, occurredUtc, null);
                }
                else
                {
                    ApplyRenamedDescendantValues(destinationEntry, movedEntry, occurredUtc);
                }

                MarkEntryDeleted(movedEntry, occurredUtc);
                continue;
            }

            if (movedEntry == renamedRoot)
            {
                movedEntry.RelativePath = destinationRelativePath;
                ApplyEntryValues(movedEntry, entry, occurredUtc, null);
                continue;
            }

            movedEntry.RelativePath = destinationRelativePath;
            movedEntry.ParentRelativePath = CatalogPath.GetParentRelativePath(movedEntry.RelativePath);
            movedEntry.Exists = true;
            movedEntry.LastScannedUtc = occurredUtc;
        }

        storageNode.LastInventoryScanUtc = occurredUtc;
        return movedEntries.Count;
    }

    private async Task<StorageNodeEntity> GetOrCreateStorageNodeAsync(string storageNodeId, CancellationToken cancellationToken)
    {
        var storageNode = await _database.StorageNodes.FindAsync([storageNodeId], cancellationToken);
        if (storageNode is not null)
        {
            return storageNode;
        }

        storageNode = new StorageNodeEntity { StorageNodeId = storageNodeId };
        _database.StorageNodes.Add(storageNode);
        return storageNode;
    }

    private static void ApplyEntryValues(FileEntryEntity target, InventoryFileEntry source, DateTime observedUtc, long? scanId)
    {
        target.Name = source.Name;
        target.ParentRelativePath = CatalogPath.GetParentRelativePath(target.RelativePath);
        target.NameSortKey = CatalogPath.GetNameSortKey(source.Name);
        target.NameSortKeyVersion = CatalogPath.NameSortKeyVersion;
        target.IsDirectory = source.IsDirectory;
        target.SizeBytes = source.SizeBytes;
        target.LastModifiedUtc = source.LastModifiedUtc.UtcDateTime;
        target.LastScannedUtc = observedUtc;
        target.Exists = true;

        if (scanId.HasValue)
        {
            target.LastSeenScanId = scanId.Value;
        }
    }

    private static void ApplyRenamedDescendantValues(FileEntryEntity target, FileEntryEntity source, DateTime observedUtc)
    {
        target.Name = source.Name;
        target.ParentRelativePath = CatalogPath.GetParentRelativePath(target.RelativePath);
        target.NameSortKey = CatalogPath.GetNameSortKey(source.Name);
        target.NameSortKeyVersion = CatalogPath.NameSortKeyVersion;
        target.IsDirectory = source.IsDirectory;
        target.SizeBytes = source.SizeBytes;
        target.LastModifiedUtc = source.LastModifiedUtc;
        target.LastScannedUtc = observedUtc;
        target.LastSeenScanId = source.LastSeenScanId;
        target.Exists = true;
    }

    private static void MarkEntryDeleted(FileEntryEntity entry, DateTime occurredUtc)
    {
        entry.Exists = false;
        entry.LastScannedUtc = occurredUtc;
    }

    private static void ValidateBatch(InventoryScanBatchPublication publication)
    {
        if (string.IsNullOrWhiteSpace(publication.StorageNodeId) || publication.ScanId <= 0 || publication.BatchNumber <= 0)
        {
            throw new ArgumentException("A scan batch requires a storage node ID, positive scan ID, and positive batch number.", nameof(publication));
        }

        if (publication.Entries.Count is < 1 or > MaximumScanBatchEntryCount)
        {
            throw new ArgumentOutOfRangeException(nameof(publication), publication.Entries.Count,
                $"A scan batch must contain between 1 and {MaximumScanBatchEntryCount} entries.");
        }

        if (publication.Entries.Any(entry => string.IsNullOrWhiteSpace(entry.RelativePath)) ||
            publication.Entries.Select(entry => entry.RelativePath).Distinct(StringComparer.Ordinal).Count() != publication.Entries.Count)
        {
            throw new ArgumentException("A scan batch must contain unique, non-empty relative paths.", nameof(publication));
        }
    }

    private static InventoryScanBatchAcknowledgement ToBatchAcknowledgement(InventoryScanEntity scan, int batchNumber) => new(
        scan.StorageNodeId, scan.ScanId, batchNumber, scan.PublishedEntryCount, DateTimeOffset.UtcNow);

    private static InventoryScanCompletedAcknowledgement ToCompletionAcknowledgement(InventoryScanEntity scan) => new(
        scan.StorageNodeId,
        scan.ScanId,
        scan.PublishedEntryCount,
        scan.MarkedDeletedEntryCount,
        scan.CompletedUtc.HasValue ? new DateTimeOffset(scan.CompletedUtc.Value, TimeSpan.Zero) : DateTimeOffset.UtcNow);
}
