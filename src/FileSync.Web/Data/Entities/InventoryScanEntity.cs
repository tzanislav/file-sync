namespace FileSync.Web.Data.Entities;

/// <summary>
/// One durable full-inventory scan session. Incomplete sessions never reconcile missing records.
/// </summary>
public sealed class InventoryScanEntity
{
    public long ScanId { get; set; }

    public string StorageNodeId { get; set; } = string.Empty;

    public StorageNodeEntity StorageNode { get; set; } = null!;

    public InventoryScanState State { get; set; }

    public DateTime StartedUtc { get; set; }

    public DateTime LastUpdatedUtc { get; set; }

    public DateTime? CompletedUtc { get; set; }

    public int LastAppliedBatchNumber { get; set; }

    public int PublishedEntryCount { get; set; }

    public int MarkedDeletedEntryCount { get; set; }
}
