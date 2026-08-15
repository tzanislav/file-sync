using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Returns bounded, cursor-paged direct children for a NAS folder.
/// </summary>
[ApiController]
[Route("api/folders")]
public sealed class FoldersController : ControllerBase
{
    private const int DefaultPageSize = 100;
    private const int MaximumPageSize = 500;

    private readonly FileCatalogService _fileCatalogService;

    public FoldersController(FileCatalogService fileCatalogService)
    {
        _fileCatalogService = fileCatalogService;
    }

    /// <summary>
    /// Gets one page of a folder's direct, currently published children.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<PublishedFolderPage>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PublishedFolderPage>> Get(
        [FromQuery] string storageNodeId,
        [FromQuery] string? parentPath,
        [FromQuery] string? cursor,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(storageNodeId))
        {
            return BadRequest("The storageNodeId query parameter is required.");
        }

        if (!TryValidateParentPath(parentPath, out var validatedParentPath))
        {
            return BadRequest("parentPath must be an empty string or a normalized relative path without leading or trailing slashes.");
        }

        var validatedPageSize = pageSize ?? DefaultPageSize;

        if (validatedPageSize is < 1 or > MaximumPageSize)
        {
            return BadRequest($"pageSize must be between 1 and {MaximumPageSize}.");
        }

        try
        {
            return Ok(await _fileCatalogService.GetFolderPageAsync(
                storageNodeId,
                validatedParentPath,
                cursor,
                validatedPageSize,
                cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }

    private static bool TryValidateParentPath(string? parentPath, out string validatedParentPath)
    {
        validatedParentPath = parentPath ?? string.Empty;

        return validatedParentPath.Length == 0 ||
            (!validatedParentPath.StartsWith('/') &&
             !validatedParentPath.EndsWith('/') &&
             !validatedParentPath.Contains('\\') &&
             !validatedParentPath.Split('/').Any(segment =>
                 string.IsNullOrWhiteSpace(segment) || segment is "." or ".."));
    }
}
