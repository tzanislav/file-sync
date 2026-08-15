namespace FileSync.Web.Models;

/// <summary>
/// Describes the result of asking a NAS connector to stop one transfer request.
/// </summary>
public sealed record DownloadRequestCancellationResult(
    bool IsCancelled,
    string? ErrorMessage,
    PublishedDownloadRequest? Request);
