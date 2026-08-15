namespace FileSync.Web.Contracts;

/// <summary>
/// One file or folder change emitted by the NAS Agent after a filesystem event.
/// </summary>
public sealed record InventoryChangePublication(
    string StorageNodeId,
    InventoryChangeKind ChangeKind,
    string RelativePath,
    InventoryFileEntry? Entry,
    string? PreviousRelativePath,
    DateTimeOffset OccurredUtc);
