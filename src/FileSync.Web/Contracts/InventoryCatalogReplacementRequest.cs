namespace FileSync.Web.Contracts;

/// <summary>
/// Requests replacement of one storage node's published inventory before a fresh full scan.
/// </summary>
public sealed record InventoryCatalogReplacementRequest(
    string StorageNodeId,
    DateTimeOffset RequestedUtc);
