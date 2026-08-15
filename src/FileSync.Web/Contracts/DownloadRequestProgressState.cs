namespace FileSync.Web.Contracts;

/// <summary>
/// A transfer state reported by the NAS connector after it has accepted a download request.
/// </summary>
public enum DownloadRequestProgressState
{
    Uploading,
    Ready,
    Failed
}
