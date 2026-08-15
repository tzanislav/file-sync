namespace FileSync.Web.Models;

/// <summary>
/// A table-of-contents record returned by the files API.
/// </summary>
public sealed record PublishedFileEntry(
    string StorageNodeId,
    string RelativePath,
    string Name,
    bool IsDirectory,
    long? SizeBytes,
    DateTimeOffset LastModifiedUtc,
    DateTimeOffset LastScannedUtc,
    bool Exists,
    bool IsCached);
