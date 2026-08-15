using FileSync.Web.Data;
using FileSync.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Services;

/// <summary>
/// Reads published inventory records from the web database for the files API.
/// </summary>
public sealed class FileCatalogService
{
    private readonly FileSyncDbContext _database;

    public FileCatalogService(FileSyncDbContext database)
    {
        _database = database;
    }

    /// <summary>
    /// Gets the current files and folders for one storage node.
    /// </summary>
    public async Task<IReadOnlyList<PublishedFileEntry>> GetByStorageNodeAsync(
        string storageNodeId,
        CancellationToken cancellationToken)
    {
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
                entry.Exists))
            .ToListAsync(cancellationToken);
    }
}
