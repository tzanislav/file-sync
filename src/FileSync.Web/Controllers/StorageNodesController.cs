using FileSync.Web.Data;
using FileSync.Web.Services;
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
    private readonly ConnectedAgentRegistry _agentRegistry;

    public StorageNodesController(FileSyncDbContext database, ConnectedAgentRegistry agentRegistry)
    {
        _database = database;
        _agentRegistry = agentRegistry;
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

    /// <summary>
    /// Removes one disconnected NAS node and all of its persisted inventory, scan, and delivery-request history.
    /// </summary>
    [HttpDelete("{storageNodeId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(string storageNodeId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(storageNodeId))
        {
            return NotFound();
        }

        if (_agentRegistry.TryGetConnectedConnectionId(storageNodeId, out _))
        {
            return Conflict("Disconnect the NAS connector before removing its storage node.");
        }

        var storageNode = await _database.StorageNodes
            .SingleOrDefaultAsync(node => node.StorageNodeId == storageNodeId, cancellationToken);
        var removedAgentSnapshot = _agentRegistry.TryRemoveDisconnected(storageNodeId);

        if (storageNode is null)
        {
            return removedAgentSnapshot ? NoContent() : NotFound();
        }

        _database.StorageNodes.Remove(storageNode);
        await _database.SaveChangesAsync(cancellationToken);
        return NoContent();
    }
}
