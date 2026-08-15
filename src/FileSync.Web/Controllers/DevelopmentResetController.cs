using FileSync.Web.Data;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Controllers;

/// <summary>
/// Provides explicit reset controls for development-only inventory and request data.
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
    /// Clears development inventory and download requests so later scans/tests can rebuild them from scratch.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ResetInventory(CancellationToken cancellationToken)
    {
        var removedRequestCount = await _database.FileRequests.ExecuteDeleteAsync(cancellationToken);
        var removedFileCount = await _database.FileEntries.ExecuteDeleteAsync(cancellationToken);
        var removedStorageNodeCount = await _database.StorageNodes.ExecuteDeleteAsync(cancellationToken);
        var message = $"Development reset removed {removedRequestCount} download requests, {removedFileCount} file entries, and {removedStorageNodeCount} storage nodes.";

        _logger.LogInformation("{Message}", message);
        _logStore.Add("Information", nameof(DevelopmentResetController), message);
        return NoContent();
    }
}
