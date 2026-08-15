using FileSync.Web.Models;

namespace FileSync.Web.Data.Entities;

/// <summary>
/// A queued request for a connector to deliver one file in a later transfer slice.
/// </summary>
public sealed class FileRequestEntity
{
    public string RequestId { get; set; } = string.Empty;

    public string StorageNodeId { get; set; } = string.Empty;

    public StorageNodeEntity StorageNode { get; set; } = null!;

    public string RelativePath { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public DownloadRequestStatus Status { get; set; }

    public DateTime RequestedUtc { get; set; }

    public DateTime? AcceptedUtc { get; set; }

    public DateTime? QueuedUtc { get; set; }

    public DateTime? UploadStartedUtc { get; set; }

    public DateTime? CompletedUtc { get; set; }

    public long? BytesTransferred { get; set; }

    public long? TotalBytes { get; set; }

    public string? ConnectorJobId { get; set; }

    public string? ObjectKey { get; set; }

    public string? DeliveryUrl { get; set; }

    public long? SourceSizeBytes { get; set; }

    public DateTime? SourceLastModifiedUtc { get; set; }

    public string? FailureMessage { get; set; }
}
