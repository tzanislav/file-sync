namespace FileSync.Web.Data.Entities;

/// <summary>
/// One persisted file or folder entry from the current published NAS inventory.
/// </summary>
public sealed class FileEntryEntity
{
    public int Id { get; set; }

    public string StorageNodeId { get; set; } = string.Empty;

    public StorageNodeEntity StorageNode { get; set; } = null!;

    public string RelativePath { get; set; } = string.Empty;

    public string ParentRelativePath { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string NameSortKey { get; set; } = string.Empty;

    public int NameSortKeyVersion { get; set; }

    public bool IsDirectory { get; set; }

    public long? SizeBytes { get; set; }

    public DateTime LastModifiedUtc { get; set; }

    public DateTime LastScannedUtc { get; set; }

    public long? LastSeenScanId { get; set; }

    public bool Exists { get; set; }
}
