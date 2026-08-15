using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Accepts multipart browser uploads and exposes their short-lived staged content only to the authenticated NAS connector.
/// </summary>
[ApiController]
[Route("api/browser-uploads")]
public sealed class BrowserUploadsController : ControllerBase
{
    private const long MaximumUploadRequestSize = 1024L * 1024 * 1024;
    private const string ConnectorKeyHeader = "X-File-Sync-Connector-Key";

    private readonly BrowserUploadService _uploadService;
    private readonly BrowserUploadStagingService _stagingService;
    private readonly ConnectorAuthenticationService _connectorAuthentication;

    public BrowserUploadsController(
        BrowserUploadService uploadService,
        BrowserUploadStagingService stagingService,
        ConnectorAuthenticationService connectorAuthentication)
    {
        _uploadService = uploadService;
        _stagingService = stagingService;
        _connectorAuthentication = connectorAuthentication;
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
        [FromForm] string targetFolderPath,
        [FromForm] List<IFormFile> files,
        CancellationToken cancellationToken)
    {
        try
        {
            var contentUrlBase = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api/browser-uploads";
            return Ok(await _uploadService.UploadAsync(
                storageNodeId,
                targetFolderPath,
                files,
                contentUrlBase,
                cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    /// <summary>
    /// Streams one staged browser upload to the connector that was registered with the shared connector key.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("{uploadId}/content")]
    public IActionResult DownloadStagedContent(string uploadId)
    {
        if (!IsConnectorAuthenticated())
        {
            return Unauthorized();
        }

        return _stagingService.TryOpenRead(uploadId, out var upload, out var content)
            ? File(content!, upload.ContentType, enableRangeProcessing: false)
            : NotFound();
    }

    private bool IsConnectorAuthenticated()
    {
        return Request.Headers.TryGetValue(ConnectorKeyHeader, out var connectionKey) &&
            _connectorAuthentication.IsValid(connectionKey.ToString());
    }
}
