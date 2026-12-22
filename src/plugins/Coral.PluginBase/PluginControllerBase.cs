using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.PluginBase;

/// <summary>The base of every plugin controller. Plugin endpoints need a sign-in.</summary>
[ApiController]
[Authorize]
[Route("api/plugin/[controller]")]
public class PluginBaseController : ControllerBase
{
}
