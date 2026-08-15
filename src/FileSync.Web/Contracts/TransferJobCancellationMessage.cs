namespace FileSync.Web.Contracts;

/// <summary>
/// Identifies one connector transfer job that the Coordinator wants to stop.
/// </summary>
public sealed record TransferJobCancellationMessage(string RequestId);
