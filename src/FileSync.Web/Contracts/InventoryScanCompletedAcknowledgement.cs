namespace FileSync.Web.Contracts;

/// <summary>
/// Reports the final reconciliation outcome for one completed inventory scan.
/// </summary>
public sealed record InventoryScanCompletedAcknowledgement(
    string StorageNodeId,
    long ScanId,
    int PublishedEntryCount,
    int MarkedDeletedEntryCount,
    DateTimeOffset CompletedUtc);
