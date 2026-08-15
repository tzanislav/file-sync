namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms that a storage node's current inventory was cleared before a replacement scan.
/// </summary>
public sealed record InventoryCatalogReplacementAcknowledgement(
    string StorageNodeId,
    int DeletedEntryCount,
    int AbandonedScanCount,
    DateTimeOffset ReplacedUtc);
