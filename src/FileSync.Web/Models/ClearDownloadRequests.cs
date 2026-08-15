namespace FileSync.Web.Models;

/// <summary>
/// Identifies the NAS node whose transfer work and request history should be reset.
/// </summary>
public sealed record ClearDownloadRequests(string StorageNodeId);
