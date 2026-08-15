namespace FileSync.Web.Contracts;

/// <summary>
/// Returned to a NAS Agent after an individual inventory change has been applied.
/// </summary>
public sealed record InventoryChangeAcknowledgement(
    string StorageNodeId,
    InventoryChangeKind ChangeKind,
    int AppliedEntryCount,
    DateTimeOffset PersistedUtc);
