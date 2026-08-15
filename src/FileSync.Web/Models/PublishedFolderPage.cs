namespace FileSync.Web.Models;

/// <summary>
/// One bounded page of direct child entries for a NAS folder.
/// </summary>
public sealed record PublishedFolderPage(
    string StorageNodeId,
    string ParentPath,
    IReadOnlyList<PublishedFileEntry> Entries,
    string? NextCursor,
    bool HasMore);
