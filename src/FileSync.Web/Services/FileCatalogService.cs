using FileSync.Web.Configuration;
using FileSync.Web.Data;
using FileSync.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FileSync.Web.Services;

/// <summary>
/// Reads published inventory records from the web database for the files API.
/// </summary>
public sealed class FileCatalogService
{
    private readonly FileSyncDbContext _database;
    private readonly S3Options _s3Options;

    public FileCatalogService(
        FileSyncDbContext database,
        IOptions<S3Options> s3Options)
    {
        _database = database;
        _s3Options = s3Options.Value;
    }

    /// <summary>
    /// Gets the current files and folders for one storage node.
    /// </summary>
    public async Task<IReadOnlyList<PublishedFileEntry>> GetByStorageNodeAsync(
        string storageNodeId,
        CancellationToken cancellationToken)
    {
        // The connector stores the current version at this stable path. The remaining
        // relative path is concatenated in the database query for each catalog entry.
        var currentObjectKeyPrefix = _s3Options.BuildObjectKeyPrefix(storageNodeId);

        return await _database.FileEntries
            .AsNoTracking()
            .Where(entry => entry.StorageNodeId == storageNodeId && entry.Exists)
            .OrderBy(entry => entry.RelativePath)
            .Select(entry => new PublishedFileEntry(
                entry.StorageNodeId,
                entry.RelativePath,
                entry.Name,
                entry.IsDirectory,
                entry.SizeBytes,
                new DateTimeOffset(entry.LastModifiedUtc, TimeSpan.Zero),
                new DateTimeOffset(entry.LastScannedUtc, TimeSpan.Zero),
                entry.Exists,
                !entry.IsDirectory &&
                entry.SizeBytes != null &&
                _database.FileRequests.Any(request =>
                    request.StorageNodeId == entry.StorageNodeId &&
                    request.RelativePath == entry.RelativePath &&
                    request.Status == DownloadRequestStatus.Ready &&
                    request.ObjectKey == currentObjectKeyPrefix + entry.RelativePath &&
                    request.SourceSizeBytes == entry.SizeBytes &&
                    request.SourceLastModifiedUtc == entry.LastModifiedUtc)))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Gets a bounded, cursor-paged set of direct children for one folder.
    /// </summary>
    public async Task<PublishedFolderPage> GetFolderPageAsync(
        string storageNodeId,
        string parentPath,
        string? encodedCursor,
        int pageSize,
        CancellationToken cancellationToken)
    {
        FolderCursorCodec.FolderCursor? cursor = null;

        if (!string.IsNullOrWhiteSpace(encodedCursor))
        {
            cursor = FolderCursorCodec.Decode(encodedCursor);

            if (!string.Equals(cursor.StorageNodeId, storageNodeId, StringComparison.Ordinal) ||
                !string.Equals(cursor.ParentPath, parentPath, StringComparison.Ordinal))
            {
                throw new ArgumentException("The cursor does not belong to the requested storage node and folder.", nameof(encodedCursor));
            }
        }

        var currentObjectKeyPrefix = _s3Options.BuildObjectKeyPrefix(storageNodeId);
        var entries = _database.FileEntries
            .AsNoTracking()
            .Where(entry =>
                entry.StorageNodeId == storageNodeId &&
                entry.Exists &&
                entry.ParentRelativePath == parentPath);

        if (cursor is not null)
        {
            entries = ApplyCursor(entries, cursor);
        }

        var page = await entries
            .OrderByDescending(entry => entry.IsDirectory)
            .ThenBy(entry => entry.NameSortKey)
            .ThenBy(entry => entry.RelativePath)
            .Take(pageSize + 1)
            .Select(entry => new FolderPageRow(
                entry.StorageNodeId,
                entry.RelativePath,
                entry.Name,
                entry.NameSortKey,
                entry.IsDirectory,
                entry.SizeBytes,
                entry.LastModifiedUtc,
                entry.LastScannedUtc,
                entry.Exists,
                !entry.IsDirectory &&
                entry.SizeBytes != null &&
                _database.FileRequests.Any(request =>
                    request.StorageNodeId == entry.StorageNodeId &&
                    request.RelativePath == entry.RelativePath &&
                    request.Status == DownloadRequestStatus.Ready &&
                    request.ObjectKey == currentObjectKeyPrefix + entry.RelativePath &&
                    request.SourceSizeBytes == entry.SizeBytes &&
                    request.SourceLastModifiedUtc == entry.LastModifiedUtc)))
            .ToListAsync(cancellationToken);

        var hasMore = page.Count > pageSize;

        if (hasMore)
        {
            page.RemoveAt(pageSize);
        }

        var nextCursor = hasMore
            ? FolderCursorCodec.Encode(
                storageNodeId,
                parentPath,
                page[^1].IsDirectory,
                page[^1].NameSortKey,
                page[^1].RelativePath)
            : null;

        return new PublishedFolderPage(
            storageNodeId,
            parentPath,
            page.Select(entry => new PublishedFileEntry(
                entry.StorageNodeId,
                entry.RelativePath,
                entry.Name,
                entry.IsDirectory,
                entry.SizeBytes,
                new DateTimeOffset(entry.LastModifiedUtc, TimeSpan.Zero),
                new DateTimeOffset(entry.LastScannedUtc, TimeSpan.Zero),
                entry.Exists,
                entry.IsCached)).ToList(),
            nextCursor,
            hasMore);
    }

    private static IQueryable<Data.Entities.FileEntryEntity> ApplyCursor(
        IQueryable<Data.Entities.FileEntryEntity> entries,
        FolderCursorCodec.FolderCursor cursor)
    {
        if (cursor.IsDirectory)
        {
            return entries.Where(entry =>
                !entry.IsDirectory ||
                (entry.IsDirectory &&
                 (entry.NameSortKey.CompareTo(cursor.NameSortKey) > 0 ||
                  (entry.NameSortKey == cursor.NameSortKey &&
                   entry.RelativePath.CompareTo(cursor.RelativePath) > 0))));
        }

        return entries.Where(entry =>
            !entry.IsDirectory &&
            (entry.NameSortKey.CompareTo(cursor.NameSortKey) > 0 ||
             (entry.NameSortKey == cursor.NameSortKey &&
              entry.RelativePath.CompareTo(cursor.RelativePath) > 0)));
    }

    private sealed record FolderPageRow(
        string StorageNodeId,
        string RelativePath,
        string Name,
        string NameSortKey,
        bool IsDirectory,
        long? SizeBytes,
        DateTime LastModifiedUtc,
        DateTime LastScannedUtc,
        bool Exists,
        bool IsCached);
}
