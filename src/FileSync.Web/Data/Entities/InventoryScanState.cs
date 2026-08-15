namespace FileSync.Web.Data.Entities;

/// <summary>
/// The durable lifecycle state of an inventory scan session.
/// </summary>
public enum InventoryScanState
{
    InProgress,
    Completed,
    Abandoned
}
