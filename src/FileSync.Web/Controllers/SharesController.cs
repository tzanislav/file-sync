using System.Net.Http.Headers;
using FileSync.Web.Models;
using FileSync.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileSync.Web.Controllers;

/// <summary>
/// Proxies File Sync files to Adimari's existing public download-link service.
/// </summary>
[ApiController]
[Route("api/shares")]
public sealed class SharesController : ControllerBase
{
    private readonly AdimariShareLinkService _shareLinkService;

    public SharesController(AdimariShareLinkService shareLinkService)
    {
        _shareLinkService = shareLinkService;
    }

    [HttpPost]
    [ProducesResponseType<PublishedShareLink>(StatusCodes.Status201Created)]
    [ProducesResponseType<string>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PublishedShareLink>> Create(
        CreateShareLink command,
        CancellationToken cancellationToken)
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var authorization) ||
            !string.Equals(authorization.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(authorization.Parameter))
        {
            return Unauthorized();
        }

        var result = await _shareLinkService.CreateAsync(command, authorization.Parameter, cancellationToken);
        return result.IsValid
            ? StatusCode(StatusCodes.Status201Created, result.ShareLink)
            : BadRequest(result.ValidationError);
    }
}
