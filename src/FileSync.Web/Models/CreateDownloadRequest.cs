namespace FileSync.Web.Models;

/// <summary>
/// The small HTTP payload used to request one currently published file.
/// </summary>
public sealed record CreateDownloadRequest(
    string StorageNodeId,
    string RelativePath);
