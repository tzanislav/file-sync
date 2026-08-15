namespace FileSync.Web.Contracts;

/// <summary>
/// A request sent by the Coordinator to one NAS connector for later file delivery.
/// </summary>
public sealed record DownloadRequestMessage(
    string RequestId,
    string StorageNodeId,
    string RelativePath,
    string FileName,
    DateTimeOffset RequestedUtc);
