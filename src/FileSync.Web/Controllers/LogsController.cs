using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Returns recent backend diagnostic events for the early React diagnostics screen.
/// </summary>
[ApiController]
[Route("api/logs")]
public sealed class LogsController : ControllerBase
{
    private readonly BackendLogStore _logStore;

    public LogsController(BackendLogStore logStore)
    {
        _logStore = logStore;
    }

    /// <summary>
    /// Gets the current bounded in-memory backend log history.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<BackendLogEntry>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<BackendLogEntry>> GetRecent()
    {
        return Ok(_logStore.GetRecentEntries());
    }
}
