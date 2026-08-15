using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Provides a development-only synthetic catalog fixture for scale testing.
/// </summary>
[ApiController]
[Route("api/development/seed-catalog")]
public sealed class DevelopmentCatalogSeedController : ControllerBase
{
    private readonly DevelopmentCatalogSeedService _seedService;
    private readonly IHostEnvironment _environment;

    public DevelopmentCatalogSeedController(
        DevelopmentCatalogSeedService seedService,
        IHostEnvironment environment)
    {
        _seedService = seedService;
        _environment = environment;
    }

    /// <summary>
    /// Generates deterministic folders and files directly in SQLite, without a NAS scan.
    /// Existing data for the node must be explicitly approved for replacement.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<SeedCatalogResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SeedCatalogResult>> Seed(
        [FromBody] SeedCatalogRequest request,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        try
        {
            return Ok(await _seedService.SeedAsync(request, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(exception.Message);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }
}
