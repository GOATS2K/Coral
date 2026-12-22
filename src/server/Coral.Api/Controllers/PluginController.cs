using Coral.Dto;
using Coral.PluginHost;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers
{
    /// <summary>Loads and unloads server plugins. Admins only.</summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    [AdminOnly]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
    public class PluginController : ControllerBase
    {
        private readonly IPluginContext _pluginContext;


        public PluginController(IPluginContext pluginContext)
        {
            _pluginContext = pluginContext;
        }

        [HttpPost]
        [Route("load")]
        [EndpointSummary("Loads the plugins in the plugin folder.")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public ActionResult LoadAllPlugins()
        {
            _pluginContext.LoadAssemblies();
            return Ok();
        }

        [HttpPost]
        [Route("unload")]
        [EndpointSummary("Unloads every loaded plugin.")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public ActionResult UnloadPlugins()
        {
            _pluginContext.UnloadAll();
            return Ok();
        }
    }
}
