namespace FileSync.Web.Models;

/// <summary>
/// A persisted download request returned to the React diagnostics and browser views.
/// </summary>
public sealed record PublishedDownloadRequest(
    string RequestId,
    string StorageNodeId,
    string RelativePath,
    string FileName,
    DownloadRequestStatus Status,
    DateTimeOffset RequestedUtc,
    DateTimeOffset? AcceptedUtc,
    DateTimeOffset? QueuedUtc,
    DateTimeOffset? UploadStartedUtc,
    DateTimeOffset? CompletedUtc,
    long? BytesTransferred,
    long? TotalBytes,
    string? ConnectorJobId,
    string? ObjectKey,
    string? DeliveryUrl,
    string? FailureMessage);
