namespace FileSync.Web.Contracts;

/// <summary>
/// Identifies one browser-uploaded S3 object that a NAS connector should retrieve and save.
/// </summary>
public sealed record BrowserUploadMessage(
    string UploadId,
    string StorageNodeId,
    string TargetFolderPath,
    string FileName,
    string ContentType,
    long Length,
    string ObjectKey);
