using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Returns a NAS storage node's currently published table of contents.
/// </summary>
[ApiController]
[Route("api/files")]
public sealed class FilesController : ControllerBase
{
    private readonly FileCatalogService _fileCatalogService;

    public FilesController(FileCatalogService fileCatalogService)
    {
        _fileCatalogService = fileCatalogService;
    }

    /// <summary>
    /// Gets all current file and folder entries for the requested NAS storage node.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<PublishedFileEntry>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PublishedFileEntry>>> GetByStorageNode(
        [FromQuery] string storageNodeId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(storageNodeId))
        {
            return BadRequest("The storageNodeId query parameter is required.");
        }

        var files = await _fileCatalogService.GetByStorageNodeAsync(storageNodeId, cancellationToken);
        return Ok(files);
    }
}
