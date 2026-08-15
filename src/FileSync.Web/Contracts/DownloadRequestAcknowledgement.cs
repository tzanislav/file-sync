namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms that a NAS connector placed a download request in its local transfer queue.
/// </summary>
public sealed record DownloadRequestAcknowledgement(
    string RequestId,
    string ConnectorJobId,
    DateTimeOffset QueuedUtc);
