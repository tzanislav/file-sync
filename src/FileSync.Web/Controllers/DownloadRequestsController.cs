using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Creates and displays download requests before byte delivery is implemented.
/// </summary>
[ApiController]
[Route("api/download-requests")]
public sealed class DownloadRequestsController : ControllerBase
{
    private readonly FileRequestService _fileRequestService;

    public DownloadRequestsController(FileRequestService fileRequestService)
    {
        _fileRequestService = fileRequestService;
    }

    /// <summary>
    /// Creates a request for one currently published file and routes it to the selected NAS connector.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<PublishedDownloadRequest>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PublishedDownloadRequest>> Create(
        CreateDownloadRequest command,
        CancellationToken cancellationToken)
    {
        var result = await _fileRequestService.CreateAsync(command, cancellationToken);

        if (!result.IsValid)
        {
            return BadRequest(result.ValidationError);
        }

        return Accepted(result.Request);
    }

    /// <summary>
    /// Stops one queued or active connector transfer while retaining its request history as Cancelled.
    /// </summary>
    [HttpPost("{requestId}/cancel")]
    [ProducesResponseType<PublishedDownloadRequest>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PublishedDownloadRequest>> Cancel(
        string requestId,
        CancellationToken cancellationToken)
    {
        var result = await _fileRequestService.CancelAsync(requestId, cancellationToken);

        return result.IsCancelled
            ? Ok(result.Request)
            : Conflict(result.ErrorMessage);
    }

    /// <summary>
    /// Cancels local transfer work on a connected NAS node and removes its persisted request history.
    /// </summary>
    [HttpPost("reset")]
    [ProducesResponseType<DownloadRequestResetResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<DownloadRequestResetResult>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DownloadRequestResetResult>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DownloadRequestResetResult>> Reset(
        ClearDownloadRequests command,
        CancellationToken cancellationToken)
    {
        var result = await _fileRequestService.ClearForStorageNodeAsync(command, cancellationToken);

        if (result.IsCleared)
        {
            return Ok(result);
        }

        return string.IsNullOrWhiteSpace(command.StorageNodeId)
            ? BadRequest(result)
            : Conflict(result);
    }

    /// <summary>
    /// Returns recent requests, optionally narrowed to one NAS storage node.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<PublishedDownloadRequest>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PublishedDownloadRequest>>> GetRecent(
        [FromQuery] string? storageNodeId,
        CancellationToken cancellationToken)
    {
        return Ok(await _fileRequestService.GetRecentAsync(storageNodeId, cancellationToken));
    }
}
