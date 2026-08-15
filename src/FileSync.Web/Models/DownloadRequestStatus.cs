namespace FileSync.Web.Models;

/// <summary>
/// The current state of a web-created download request.
/// </summary>
public enum DownloadRequestStatus
{
    Requested,
    Accepted,
    Queued,
    Uploading,
    Ready,
    Failed,
    Cancelled
}
