namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms the durable generation assigned to one inventory scan session.
/// </summary>
public sealed record InventoryScanStartedAcknowledgement(
    string StorageNodeId,
    long ScanId,
    DateTimeOffset StartedUtc);
