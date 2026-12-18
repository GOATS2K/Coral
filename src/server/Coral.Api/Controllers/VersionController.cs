using Coral.Api.Updates;
using Coral.Configuration;
using Coral.Dto;
using Coral.Dto.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class VersionController(BuildInfo build, UpdateCheck updates) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("The server's version, commit and commit date, and the newest Coral release. Commit and date are null for a build without git. Latest is null when unknown or the update check is off.")]
    [ProducesResponseType<ServerVersionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public ActionResult<ServerVersionDto> ServerVersion() =>
        new ServerVersionDto { Version = build.Version, Commit = build.Commit, Date = build.Date, Latest = updates.Latest };
}
