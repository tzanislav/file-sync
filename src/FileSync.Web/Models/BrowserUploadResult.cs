namespace FileSync.Web.Models;

/// <summary>
/// The result for one file in a browser upload selection.
/// </summary>
public sealed record BrowserUploadResult(
    string FileName,
    long Length,
    bool IsUploaded,
    string? RelativePath,
    string? ErrorMessage);
