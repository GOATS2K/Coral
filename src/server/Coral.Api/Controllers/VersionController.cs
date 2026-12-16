using Coral.Configuration;
using Coral.Dto;
using Coral.Dto.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class VersionController(BuildInfo build) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("The server's version, commit and commit date. Commit and date are null for a build without git.")]
    [ProducesResponseType<ServerVersionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public ActionResult<ServerVersionDto> ServerVersion() =>
        new ServerVersionDto { Version = build.Version, Commit = build.Commit, Date = build.Date };
}
