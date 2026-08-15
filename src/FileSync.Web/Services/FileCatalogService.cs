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
}
