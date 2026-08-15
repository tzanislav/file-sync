namespace FileSync.Web.Contracts;

/// <summary>
/// Returned to a NAS Agent after the web database has persisted its inventory snapshot.
/// </summary>
public sealed record InventoryPublishAcknowledgement(
    string StorageNodeId,
    int PublishedEntryCount,
    DateTimeOffset PersistedUtc);
