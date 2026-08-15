using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;

namespace FileSync.Web.Services;

/// <summary>
/// Keeps browser uploads on coordinator-local storage only while a connected NAS connector retrieves them.
/// </summary>
public sealed class BrowserUploadStagingService
{
    private readonly string _stagingDirectory;
    private readonly ConcurrentDictionary<string, StagedBrowserUpload> _uploads = new(StringComparer.Ordinal);

    public BrowserUploadStagingService(IHostEnvironment environment)
    {
        _stagingDirectory = Path.Combine(environment.ContentRootPath, "App_Data", "browser-uploads");
        Directory.CreateDirectory(_stagingDirectory);

        // Staging records are intentionally in-memory. A connector can only receive a new upload while the
        // corresponding browser request is active, so files left by an interrupted process are no longer usable.
        foreach (var orphan in Directory.EnumerateFiles(_stagingDirectory))
        {
            File.Delete(orphan);
        }
    }

    /// <summary>
    /// Copies one multipart file to a private coordinator-local staging file.
    /// </summary>
    public async Task<StagedBrowserUpload> StageAsync(IFormFile file, CancellationToken cancellationToken)
    {
        var fileName = Path.GetFileName(file.FileName.Replace('\\', '/'));

        if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or "..")
        {
            throw new InvalidOperationException("Each uploaded file must have a file name.");
        }

        var uploadId = Guid.NewGuid().ToString("N");
        var stagingPath = Path.Combine(_stagingDirectory, uploadId);

        try
        {
            await using var destination = new FileStream(
                stagingPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1024 * 1024,
                useAsync: true);
            await using var source = file.OpenReadStream();
            await source.CopyToAsync(destination, cancellationToken);

            var upload = new StagedBrowserUpload(
                uploadId,
                fileName,
                string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
                file.Length,
                stagingPath);
            _uploads[uploadId] = upload;
            return upload;
        }
        catch
        {
            TryDelete(stagingPath);
            throw;
        }
    }

    /// <summary>
    /// Opens a staged file for an authenticated connector to stream.
    /// </summary>
    public bool TryOpenRead(string uploadId, out StagedBrowserUpload upload, out Stream? content)
    {
        if (_uploads.TryGetValue(uploadId, out upload!) && File.Exists(upload.StagingPath))
        {
            content = new FileStream(upload.StagingPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, useAsync: true);
            return true;
        }

        upload = default!;
        content = null;
        return false;
    }

    /// <summary>
    /// Removes staged content once the connector has safely stored it on the NAS.
    /// </summary>
    public void Complete(string uploadId)
    {
        if (_uploads.TryRemove(uploadId, out var upload))
        {
            TryDelete(upload.StagingPath);
        }
    }

    private static void TryDelete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

/// <summary>
/// Immutable coordinator-local metadata for one staged browser upload.
/// </summary>
public sealed record StagedBrowserUpload(
    string UploadId,
    string FileName,
    string ContentType,
    long Length,
    string StagingPath);
