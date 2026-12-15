using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>The server configuration file. Admins only: it holds file paths and server settings.</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[AdminOnly]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
public class ConfigurationController : ControllerBase
{
    /// <summary>The server configuration. The JWT secret is never returned: jwt.secret is always empty.</summary>
    [HttpGet]
    [ProducesResponseType<ServerConfiguration>(StatusCodes.Status200OK)]
    public ActionResult<ServerConfiguration> GetConfiguration()
    {
        var config = ReadConfiguration();
        config.Jwt.Secret = string.Empty;
        return Ok(config);
    }

    /// <summary>Replaces the server configuration. jwt.secret in the body is ignored: the stored secret is kept.</summary>
    [HttpPut]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status500InternalServerError)]
    public IActionResult UpdateConfiguration([FromBody] ServerConfiguration config)
    {
        try
        {
            config.Jwt.Secret = ReadConfiguration().Jwt.Secret;
            ApplicationConfiguration.WriteConfiguration(config);
            return NoContent();
        }
        catch (Exception ex)
        {
            return StatusCode(500, new ApiError("Couldn’t save the settings. Check the server log."));
        }
    }

    private static ServerConfiguration ReadConfiguration()
    {
        var config = new ServerConfiguration();
        ApplicationConfiguration.GetConfiguration().Bind(config);
        return config;
    }
}
