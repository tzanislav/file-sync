namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms that a Coordinator-requested transfer queue reset reached the NAS connector.
/// </summary>
public sealed record TransferQueueResetAcknowledgement(
    int RemovedQueuedJobCount,
    bool ActiveJobCancellationRequested,
    DateTimeOffset ResetUtc);
