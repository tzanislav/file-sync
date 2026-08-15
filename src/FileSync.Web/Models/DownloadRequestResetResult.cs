namespace FileSync.Web.Models;

/// <summary>
/// Describes a coordinated reset of local connector work and persisted request history.
/// </summary>
public sealed record DownloadRequestResetResult(
    bool IsCleared,
    string? ErrorMessage,
    int RemovedRequestCount,
    int RemovedQueuedJobCount,
    bool ActiveJobCancellationRequested,
    DateTimeOffset? ResetUtc);
