using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Returns the in-memory list of NAS Agents known to the basic web backend.
/// </summary>
[ApiController]
[Route("api/agents")]
public sealed class AgentsController : ControllerBase
{
    private readonly ConnectedAgentRegistry _agentRegistry;

    public AgentsController(ConnectedAgentRegistry agentRegistry)
    {
        _agentRegistry = agentRegistry;
    }

    /// <summary>
    /// Gets the current connection state for every NAS Agent registered since backend startup.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ConnectedAgentSnapshot>>(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<ConnectedAgentSnapshot>> GetAll()
    {
        return Ok(_agentRegistry.GetAll());
    }
}
