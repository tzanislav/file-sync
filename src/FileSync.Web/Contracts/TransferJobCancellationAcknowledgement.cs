namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms whether the NAS connector found and cancelled one persisted transfer job.
/// </summary>
public sealed record TransferJobCancellationAcknowledgement(
    string RequestId,
    bool IsCancelled,
    bool ActiveJobCancellationRequested,
    DateTimeOffset CancelledUtc);
