namespace FileSync.Web.Contracts;

/// <summary>
/// Opens a new full-inventory scan session for one NAS storage node.
/// </summary>
public sealed record InventoryScanStartPublication(
    string StorageNodeId,
    DateTimeOffset StartedUtc);
