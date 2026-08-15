namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms that one numbered inventory scan batch is durable.
/// </summary>
public sealed record InventoryScanBatchAcknowledgement(
    string StorageNodeId,
    long ScanId,
    int BatchNumber,
    int PublishedEntryCount,
    DateTimeOffset PersistedUtc);
