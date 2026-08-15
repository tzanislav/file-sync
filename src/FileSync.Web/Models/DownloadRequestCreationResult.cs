namespace FileSync.Web.Models;

/// <summary>
/// Returns either a persisted request or a validation message for the download-request API.
/// </summary>
public sealed record DownloadRequestCreationResult(
    PublishedDownloadRequest? Request,
    string? ValidationError)
{
    public bool IsValid => ValidationError is null;
}
