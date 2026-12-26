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
    /// <summary>The server configuration. The secrets are never returned: jwt.secret and lastFm.sharedSecret are always empty.</summary>
    [HttpGet]
    [ProducesResponseType<ServerConfiguration>(StatusCodes.Status200OK)]
    public ActionResult<ServerConfiguration> GetConfiguration()
    {
        var config = ReadConfiguration();
        config.Jwt.Secret = string.Empty;
        config.LastFm.SharedSecret = string.Empty;
        return Ok(config);
    }

    /// <summary>Replaces the server configuration. jwt.secret and lastFm.sharedSecret in the body are ignored: the stored ones are kept.</summary>
    [HttpPut]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status500InternalServerError)]
    public IActionResult UpdateConfiguration([FromBody] ServerConfiguration config)
    {
        try
        {
            var stored = ReadConfiguration();
            config.Jwt.Secret = stored.Jwt.Secret;
            config.LastFm.SharedSecret = stored.LastFm.SharedSecret;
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
