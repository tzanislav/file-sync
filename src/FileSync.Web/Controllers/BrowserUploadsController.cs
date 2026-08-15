using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Accepts multipart browser uploads, stores them temporarily in S3, and asks the NAS connector to retrieve them.
/// </summary>
[ApiController]
[Route("api/browser-uploads")]
public sealed class BrowserUploadsController : ControllerBase
{
    private const long MaximumUploadRequestSize = 1024L * 1024 * 1024;
    private readonly BrowserUploadService _uploadService;

    public BrowserUploadsController(
        BrowserUploadService uploadService)
    {
        _uploadService = uploadService;
    }

    /// <summary>
    /// Saves one or more browser-selected files into the folder currently open in the catalog.
    /// </summary>
    [HttpPost]
    [RequestSizeLimit(MaximumUploadRequestSize)]
    [ProducesResponseType<IReadOnlyList<BrowserUploadResult>>(StatusCodes.Status200OK)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<BrowserUploadResult>>> Upload(
        [FromForm] string storageNodeId,
        [FromForm] string? targetFolderPath,
        [FromForm] List<IFormFile> files,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _uploadService.UploadAsync(
                storageNodeId,
                targetFolderPath ?? string.Empty,
                files,
                cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(exception.Message);
        }
    }

}
