namespace FileSync.Web.Contracts;

/// <summary>
/// A NAS connector update for the delivery state of one download request.
/// </summary>
public sealed record DownloadRequestProgressMessage(
    string RequestId,
    DownloadRequestProgressState State,
    DateTimeOffset OccurredUtc,
    long? BytesTransferred,
    long? TotalBytes,
    string? ObjectKey,
    string? DeliveryUrl,
    string? FailureMessage,
    long? SourceSizeBytes,
    DateTimeOffset? SourceLastModifiedUtc);
