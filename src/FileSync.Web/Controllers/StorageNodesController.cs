using FileSync.Web.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FileSync.Web.Controllers;

/// <summary>
/// Lists storage nodes with persisted catalog data, including development fixtures without a live connector.
/// </summary>
[ApiController]
[Route("api/storage-nodes")]
public sealed class StorageNodesController : ControllerBase
{
    private readonly FileSyncDbContext _database;

    public StorageNodesController(FileSyncDbContext database)
    {
        _database = database;
    }

    /// <summary>
    /// Gets storage node identifiers that have published catalog records.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<string>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<string>>> GetAll(CancellationToken cancellationToken)
    {
        return Ok(await _database.StorageNodes
            .AsNoTracking()
            .OrderBy(storageNode => storageNode.StorageNodeId)
            .Select(storageNode => storageNode.StorageNodeId)
            .ToListAsync(cancellationToken));
    }
}
