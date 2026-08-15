using System.Diagnostics;
using FileSync.Web.Data;
using FileSync.Web.Data.Entities;
using FileSync.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Services;

/// <summary>
/// Generates large deterministic catalogs directly in the development database.
/// It deliberately does not create NAS files or publish SignalR inventory messages.
/// </summary>
public sealed class DevelopmentCatalogSeedService
{
    private const int InsertBatchSize = 1_000;
    // Keep top-level folders deliberately numerous so the fixture exercises root paging,
    // while each leaf still has enough files to exercise deep-folder paging.
    private const int SectionsPerCatalog = 2;
    private const int LeafFoldersPerSection = 2;
    private const int MaximumFileCount = 1_000_000;
    private const int MaximumFilesPerLeafFolder = 1_000;

    private readonly FileSyncDbContext _database;
    private readonly BackendLogStore _logStore;
    private readonly ILogger<DevelopmentCatalogSeedService> _logger;

    public DevelopmentCatalogSeedService(
        FileSyncDbContext database,
        BackendLogStore logStore,
        ILogger<DevelopmentCatalogSeedService> logger)
    {
        _database = database;
        _logStore = logStore;
        _logger = logger;
    }

    /// <summary>
    /// Replaces an explicitly approved development node with a bounded-batch synthetic catalog.
    /// </summary>
    public async Task<SeedCatalogResult> SeedAsync(
        SeedCatalogRequest request,
        CancellationToken cancellationToken)
    {
        ValidateRequest(request);

        var hasExistingData = await _database.FileEntries.AnyAsync(
                entry => entry.StorageNodeId == request.StorageNodeId,
                cancellationToken)
            || await _database.FileRequests.AnyAsync(
                fileRequest => fileRequest.StorageNodeId == request.StorageNodeId,
                cancellationToken);

        if (hasExistingData && !request.ReplaceExisting)
        {
            throw new InvalidOperationException(
                $"Storage node '{request.StorageNodeId}' already contains development data. Set replaceExisting to true to remove it before seeding.");
        }

        var seededUtc = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();

        if (hasExistingData)
        {
            await _database.FileRequests
                .Where(fileRequest => fileRequest.StorageNodeId == request.StorageNodeId)
                .ExecuteDeleteAsync(cancellationToken);
            await _database.FileEntries
                .Where(entry => entry.StorageNodeId == request.StorageNodeId)
                .ExecuteDeleteAsync(cancellationToken);
        }

        var storageNode = await _database.StorageNodes.FindAsync([request.StorageNodeId], cancellationToken);
        if (storageNode is null)
        {
            _database.StorageNodes.Add(new StorageNodeEntity
            {
                StorageNodeId = request.StorageNodeId,
                LastInventoryScanUtc = seededUtc.UtcDateTime
            });
        }
        else
        {
            storageNode.LastInventoryScanUtc = seededUtc.UtcDateTime;
        }

        await _database.SaveChangesAsync(cancellationToken);
        _database.ChangeTracker.Clear();

        var batch = new List<FileEntryEntity>(InsertBatchSize);
        var directoryCount = 0;
        var batchCount = 0;
        var leafFolderCount = (request.FileCount + request.FilesPerLeafFolder - 1) / request.FilesPerLeafFolder;

        for (var leafFolderIndex = 0; leafFolderIndex < leafFolderCount; leafFolderIndex++)
        {
            var catalogIndex = leafFolderIndex / (SectionsPerCatalog * LeafFoldersPerSection);
            var sectionIndex = (leafFolderIndex / LeafFoldersPerSection) % SectionsPerCatalog;
            var catalogName = $"Catalog-{catalogIndex:D4}";
            var sectionName = $"Section-{sectionIndex:D2}";
            var sectionPath = $"{catalogName}/{sectionName}";
            var leafPath = $"{sectionPath}/Batch-{leafFolderIndex:D6}";

            if (leafFolderIndex % (SectionsPerCatalog * LeafFoldersPerSection) == 0)
            {
                AddDirectory(batch, request.StorageNodeId, catalogName, catalogName, seededUtc);
                directoryCount++;
            }

            if (leafFolderIndex % LeafFoldersPerSection == 0)
            {
                AddDirectory(batch, request.StorageNodeId, sectionPath, sectionName, seededUtc);
                directoryCount++;
            }

            AddDirectory(batch, request.StorageNodeId, leafPath, $"Batch-{leafFolderIndex:D6}", seededUtc);
            directoryCount++;

            var firstFileIndex = leafFolderIndex * request.FilesPerLeafFolder;
            var fileCountInLeafFolder = Math.Min(request.FilesPerLeafFolder, request.FileCount - firstFileIndex);

            for (var fileOffset = 0; fileOffset < fileCountInLeafFolder; fileOffset++)
            {
                var fileIndex = firstFileIndex + fileOffset;
                var fileName = $"file-{fileIndex + 1:D8}.{GetFileExtension(fileIndex)}";
                batch.Add(new FileEntryEntity
                {
                    StorageNodeId = request.StorageNodeId,
                    RelativePath = $"{leafPath}/{fileName}",
                    ParentRelativePath = leafPath,
                    Name = fileName,
                    NameSortKey = CatalogPath.GetNameSortKey(fileName),
                    NameSortKeyVersion = CatalogPath.NameSortKeyVersion,
                    IsDirectory = false,
                    SizeBytes = 1_024 + ((fileIndex * 7_919L) % 50_000_000),
                    LastModifiedUtc = seededUtc.UtcDateTime.AddMinutes(-(fileIndex % 10_080)),
                    LastScannedUtc = seededUtc.UtcDateTime,
                    Exists = true
                });

                if (batch.Count >= InsertBatchSize)
                {
                    await SaveBatchAsync(batch, cancellationToken);
                    batchCount++;
                }
            }
        }

        if (batch.Count > 0)
        {
            await SaveBatchAsync(batch, cancellationToken);
            batchCount++;
        }

        stopwatch.Stop();
        var result = new SeedCatalogResult(
            request.StorageNodeId,
            request.FileCount,
            directoryCount,
            request.FileCount + directoryCount,
            batchCount,
            seededUtc,
            stopwatch.Elapsed);
        var message = $"Seeded {result.TotalEntryCount} synthetic catalog entries ({result.FileCount} files and {result.DirectoryCount} directories) for {result.StorageNodeId} in {result.Elapsed.TotalSeconds:F1} seconds across {result.BatchCount} batches.";

        _logger.LogInformation("{Message}", message);
        _logStore.Add("Information", nameof(DevelopmentCatalogSeedService), message);
        return result;
    }

    private async Task SaveBatchAsync(List<FileEntryEntity> batch, CancellationToken cancellationToken)
    {
        _database.FileEntries.AddRange(batch);
        await _database.SaveChangesAsync(cancellationToken);
        _database.ChangeTracker.Clear();
        batch.Clear();
    }

    private static void AddDirectory(
        List<FileEntryEntity> batch,
        string storageNodeId,
        string relativePath,
        string name,
        DateTimeOffset seededUtc)
    {
        batch.Add(new FileEntryEntity
        {
            StorageNodeId = storageNodeId,
            RelativePath = relativePath,
            ParentRelativePath = CatalogPath.GetParentRelativePath(relativePath),
            Name = name,
            NameSortKey = CatalogPath.GetNameSortKey(name),
            NameSortKeyVersion = CatalogPath.NameSortKeyVersion,
            IsDirectory = true,
            SizeBytes = null,
            LastModifiedUtc = seededUtc.UtcDateTime,
            LastScannedUtc = seededUtc.UtcDateTime,
            Exists = true
        });
    }

    private static string GetFileExtension(int fileIndex) => (fileIndex % 4) switch
    {
        0 => "pdf",
        1 => "jpg",
        2 => "csv",
        _ => "zip"
    };

    private static void ValidateRequest(SeedCatalogRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.StorageNodeId) || request.StorageNodeId.Length > 200)
        {
            throw new ArgumentException("storageNodeId is required and must be 200 characters or fewer.", nameof(request));
        }

        if (request.FileCount is < 1 or > MaximumFileCount)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.FileCount,
                $"fileCount must be between 1 and {MaximumFileCount:N0}.");
        }

        if (request.FilesPerLeafFolder is < 1 or > MaximumFilesPerLeafFolder)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.FilesPerLeafFolder,
                $"filesPerLeafFolder must be between 1 and {MaximumFilesPerLeafFolder:N0}.");
        }
    }
}
