using Amazon.S3;
using FileSync.Web.Data;
using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Controllers;

/// <summary>
/// Streams a completed S3 delivery through the web backend as a browser download.
/// </summary>
[ApiController]
[Route("api/downloads")]
public sealed class DownloadsController : ControllerBase
{
    private readonly FileSyncDbContext _database;
    private readonly S3ObjectDownloadService _s3ObjectDownloadService;
    private readonly BackendLogStore _logStore;
    private readonly ILogger<DownloadsController> _logger;

    public DownloadsController(
        FileSyncDbContext database,
        S3ObjectDownloadService s3ObjectDownloadService,
        BackendLogStore logStore,
        ILogger<DownloadsController> logger)
    {
        _database = database;
        _s3ObjectDownloadService = s3ObjectDownloadService;
        _logStore = logStore;
        _logger = logger;
    }

    /// <summary>
    /// Downloads a previously completed file request without exposing its S3 object URL.
    /// </summary>
    [HttpGet("{requestId}")]
    public async Task<IActionResult> Download(string requestId, CancellationToken cancellationToken)
    {
        var request = await _database.FileRequests
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.RequestId == requestId &&
                    candidate.Status == DownloadRequestStatus.Ready &&
                    candidate.ObjectKey != null,
                cancellationToken);

        if (request is null)
        {
            return NotFound("The requested completed delivery was not found.");
        }

        try
        {
            var download = await _s3ObjectDownloadService.OpenAsync(request.ObjectKey!, cancellationToken);
            HttpContext.Response.RegisterForDispose(download);
            LogInformation($"Streaming completed S3 object {request.ObjectKey} for download request {request.RequestId}.");

            return File(
                download.Response.ResponseStream,
                download.Response.Headers.ContentType ?? "application/octet-stream",
                request.FileName);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            LogWarning($"Completed S3 object {request.ObjectKey} was not found for download request {request.RequestId}.");
            return NotFound("The completed S3 object is no longer available.");
        }
        catch (Exception exception)
        {
            LogError(exception, $"S3 object {request.ObjectKey} could not be streamed for download request {request.RequestId}.");
            return StatusCode(StatusCodes.Status502BadGateway, "The completed object could not be read from S3.");
        }
    }

    private void LogInformation(string message)
    {
        _logger.LogInformation("{Message}", message);
        _logStore.Add("Information", nameof(DownloadsController), message);
    }

    private void LogWarning(string message)
    {
        _logger.LogWarning("{Message}", message);
        _logStore.Add("Warning", nameof(DownloadsController), message);
    }

    private void LogError(Exception exception, string message)
    {
        _logger.LogError(exception, "{Message}", message);
        _logStore.Add("Error", nameof(DownloadsController), $"{message} {exception.Message}");
    }
}
