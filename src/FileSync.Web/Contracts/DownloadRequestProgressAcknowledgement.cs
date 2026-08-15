namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms that the web backend persisted a connector delivery-state update.
/// </summary>
public sealed record DownloadRequestProgressAcknowledgement(
    string RequestId,
    DownloadRequestProgressState State,
    DateTimeOffset RecordedUtc);
