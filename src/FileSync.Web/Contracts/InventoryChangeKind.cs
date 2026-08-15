namespace FileSync.Web.Contracts;

/// <summary>
/// The kind of individual table-of-contents update sent by a NAS folder watcher.
/// </summary>
public enum InventoryChangeKind
{
    Upsert,
    Delete,
    Rename
}
