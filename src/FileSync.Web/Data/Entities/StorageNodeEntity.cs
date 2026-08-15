namespace FileSync.Web.Data.Entities;

/// <summary>
/// One NAS connector that has published inventory to the web database.
/// </summary>
public sealed class StorageNodeEntity
{
    public string StorageNodeId { get; set; } = string.Empty;

    public DateTime LastInventoryScanUtc { get; set; }

    public List<FileEntryEntity> FileEntries { get; set; } = [];

    public List<FileRequestEntity> FileRequests { get; set; } = [];

    public List<InventoryScanEntity> InventoryScans { get; set; } = [];
}
