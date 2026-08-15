namespace FileSync.Web.Contracts;

/// <summary>
/// A complete NAS folder table-of-contents snapshot received over the Agent hub.
/// </summary>
public sealed record InventorySnapshotPublication(
    string StorageNodeId,
    DateTimeOffset ScannedUtc,
    IReadOnlyList<InventoryFileEntry> Entries);
