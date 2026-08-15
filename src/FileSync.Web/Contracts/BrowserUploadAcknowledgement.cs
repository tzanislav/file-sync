namespace FileSync.Web.Contracts;

/// <summary>
/// Confirms that a NAS connector saved one browser upload.
/// </summary>
public sealed record BrowserUploadAcknowledgement(
    string UploadId,
    string RelativePath,
    long SizeBytes,
    DateTimeOffset LastModifiedUtc,
    DateTimeOffset CompletedUtc);
