namespace FileSync.Web.Contracts;

/// <summary>
/// A bounded, ordered group of records observed during one full inventory scan.
/// </summary>
public sealed record InventoryScanBatchPublication(
    string StorageNodeId,
    long ScanId,
    int BatchNumber,
    IReadOnlyList<InventoryFileEntry> Entries);
