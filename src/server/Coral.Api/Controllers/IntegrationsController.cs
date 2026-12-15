using Coral.Dto;
using System.Security.Claims;
using Coral.Dto.Integrations;
using Coral.Services.Integrations;
using Coral.Services.Integrations.LastFm;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class IntegrationsController : ControllerBase
{
    private readonly IIntegrationService _integrationService;
    private readonly ILastFmIntegrationService _lastFmService;

    public IntegrationsController(
        IIntegrationService integrationService,
        ILastFmIntegrationService lastFmService)
    {
        _integrationService = integrationService;
        _lastFmService = lastFmService;
    }

    private Guid? GetCurrentUserId()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(userIdClaim, out var userId) ? userId : null;
    }

    [HttpGet]
    public async Task<ActionResult<List<UserIntegrationDto>>> GetIntegrations()
    {
        var userId = GetCurrentUserId();
        if (userId == null)
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        var integrations = await _integrationService.GetUserIntegrationsAsync(userId.Value);
        var result = new List<UserIntegrationDto>();

        foreach (var integration in integrations)
        {
            var dto = new UserIntegrationDto
            {
                IntegrationName = integration.IntegrationName,
                DisplayName = GetDisplayName(integration.IntegrationName),
                ExternalUsername = await GetExternalUsername(userId.Value, integration.IntegrationName)
            };
            result.Add(dto);
        }

        return Ok(result);
    }

    [HttpGet("available")]
    public ActionResult<List<AvailableIntegrationDto>> GetAvailableIntegrations()
    {
        var available = new List<AvailableIntegrationDto>
        {
            new()
            {
                Name = LastFmIntegrationService.IntegrationName,
                DisplayName = "Last.fm",
                Description = "Send the tracks you play to Last.fm."
            }
        };

        return Ok(available);
    }

    private static string GetDisplayName(string integrationName)
    {
        return integrationName switch
        {
            "LastFm" => "Last.fm",
            _ => integrationName
        };
    }

    private async Task<string?> GetExternalUsername(Guid userId, string integrationName)
    {
        if (integrationName == LastFmIntegrationService.IntegrationName)
        {
            var config = await _lastFmService.GetConfigAsync(userId);
            return config?.Username;
        }

        return null;
    }
}
