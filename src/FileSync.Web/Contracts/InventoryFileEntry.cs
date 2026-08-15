namespace FileSync.Web.Contracts;

/// <summary>
/// One relative-path file or folder record received from a NAS inventory scan.
/// </summary>
public sealed record InventoryFileEntry(
    string RelativePath,
    string Name,
    bool IsDirectory,
    long? SizeBytes,
    DateTimeOffset LastModifiedUtc);
