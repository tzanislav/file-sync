using FileSync.Web.Data;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Controllers;

/// <summary>
/// Provides explicit reset controls for development-only inventory data.
/// </summary>
[ApiController]
[Route("api/development/reset-database")]
public sealed class DevelopmentResetController : ControllerBase
{
    private readonly FileSyncDbContext _database;
    private readonly BackendLogStore _logStore;
    private readonly ILogger<DevelopmentResetController> _logger;

    public DevelopmentResetController(
        FileSyncDbContext database,
        BackendLogStore logStore,
        ILogger<DevelopmentResetController> logger)
    {
        _database = database;
        _logStore = logStore;
        _logger = logger;
    }

    /// <summary>
    /// Clears the development table of contents so a later scan can rebuild it from scratch.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ResetInventory(CancellationToken cancellationToken)
    {
        var removedFileCount = await _database.FileEntries.ExecuteDeleteAsync(cancellationToken);
        var removedStorageNodeCount = await _database.StorageNodes.ExecuteDeleteAsync(cancellationToken);
        var message = $"Development inventory reset removed {removedFileCount} file entries and {removedStorageNodeCount} storage nodes.";

        _logger.LogInformation("{Message}", message);
        _logStore.Add("Information", nameof(DevelopmentResetController), message);
        return NoContent();
    }
}
