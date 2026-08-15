namespace FileSync.Web.Contracts;

/// <summary>
/// Marks an inventory scan as complete and authorizes final missing-entry reconciliation.
/// </summary>
public sealed record InventoryScanCompletionPublication(
    string StorageNodeId,
    long ScanId,
    DateTimeOffset CompletedUtc);
