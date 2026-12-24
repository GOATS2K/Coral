using Coral.Dto;
using System.Security.Claims;
using Coral.Dto.Integrations;
using Coral.Services.Integrations.LastFm;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[ApiController]
[Route("api/integrations/lastfm")]
[Authorize]
public class LastFmController : ControllerBase
{
    private readonly ILastFmIntegrationService _lastFmService;

    public LastFmController(ILastFmIntegrationService lastFmService)
    {
        _lastFmService = lastFmService;
    }

    private Guid? GetCurrentUserId()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(userIdClaim, out var userId) ? userId : null;
    }

    [HttpGet]
    public async Task<ActionResult<LastFmConfigResponse>> GetLastFmConfig()
    {
        var userId = GetCurrentUserId();
        if (userId == null)
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        var config = await _lastFmService.GetConfigAsync(userId.Value);
        if (config == null)
        {
            return Ok(new LastFmConfigResponse
            {
                HasCredentials = false,
                IsConnected = false,
                Username = null
            });
        }

        return Ok(new LastFmConfigResponse
        {
            HasCredentials = !string.IsNullOrEmpty(config.ApiKey),
            IsConnected = !string.IsNullOrEmpty(config.SessionKey),
            Username = config.Username
        });
    }

    [HttpPost]
    public async Task<ActionResult> SaveLastFmConfig([FromBody] LastFmConfigRequest request)
    {
        var userId = GetCurrentUserId();
        if (userId == null)
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        // Get existing config to preserve session if it exists
        var existingConfig = await _lastFmService.GetConfigAsync(userId.Value);

        var config = new LastFmUserConfig
        {
            ApiKey = request.ApiKey,
            SharedSecret = request.SharedSecret,
            SessionKey = existingConfig?.SessionKey,
            Username = existingConfig?.Username
        };

        await _lastFmService.SaveConfigAsync(userId.Value, config);
        return Ok();
    }

    [HttpGet("authorize")]
    public async Task<IActionResult> Authorize()
    {
        var userId = GetCurrentUserId();
        if (userId == null)
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        var config = await _lastFmService.GetConfigAsync(userId.Value);
        if (config == null || string.IsNullOrEmpty(config.ApiKey))
        {
            return BadRequest(new ApiError("Save your Last.fm API key first."));
        }

        // Generate callback token
        var callbackToken = _lastFmService.CreateCallbackToken(userId.Value);

        // Build backend callback URL (proxy-aware)
        var scheme = Request.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? Request.Scheme;
        var host = Request.Headers["X-Forwarded-Host"].FirstOrDefault() ?? Request.Host.ToString();
        var callbackUrl = $"{scheme}://{host}/api/integrations/lastfm/callback/{callbackToken}";

        // Embed frontend origin from Referer header so the callback can redirect back to the SPA
        var referer = Request.Headers.Referer.ToString();
        if (!string.IsNullOrEmpty(referer) && Uri.TryCreate(referer, UriKind.Absolute, out var refererUri))
        {
            var frontendOrigin = refererUri.GetLeftPart(UriPartial.Authority);
            var returnUrl = $"{frontendOrigin}/integrations/callback";
            callbackUrl += $"?returnUrl={Uri.EscapeDataString(returnUrl)}";
        }

        // Redirect to Last.fm authorization
        var authUrl = _lastFmService.GetAuthorizationUrl(config, callbackUrl);
        return Redirect(authUrl);
    }

    [HttpGet("callback/{callbackToken}")]
    [AllowAnonymous]
    public async Task<IActionResult> Callback(string callbackToken, [FromQuery] string token, [FromQuery] string? returnUrl)
    {
        // Validate callback token and get userId
        var userId = _lastFmService.ValidateCallbackToken(callbackToken);
        if (userId == null)
            // Anyone can open this address with any returnUrl: without our token it leads back to Coral, never elsewhere
            return BuildCallbackRedirect(null, success: false, error: "invalid_token");

        // Get user's config
        var config = await _lastFmService.GetConfigAsync(userId.Value);
        if (config == null)
            return BuildCallbackRedirect(returnUrl, success: false, error: "no_config");

        // Exchange token for session
        var result = await _lastFmService.ExchangeTokenForSessionAsync(config, token);
        if (result == null)
            return BuildCallbackRedirect(returnUrl, success: false, error: "exchange_failed");

        // Update config with session info
        config.SessionKey = result.SessionKey;
        config.Username = result.Username;
        await _lastFmService.SaveConfigAsync(userId.Value, config);

        return BuildCallbackRedirect(returnUrl, success: true, error: null);
    }

    private RedirectResult BuildCallbackRedirect(string? returnUrl, bool success, string? error)
    {
        var basePath = string.IsNullOrEmpty(returnUrl) ? "/integrations/callback" : returnUrl;
        var query = success ? "?success=true" : $"?success=false&error={Uri.EscapeDataString(error ?? "unknown")}";
        return Redirect($"{basePath}{query}");
    }

    [HttpDelete("session")]
    public async Task<ActionResult> DisconnectLastFmSession()
    {
        var userId = GetCurrentUserId();
        if (userId == null)
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

        var disconnected = await _lastFmService.DisconnectSessionAsync(userId.Value);
        if (!disconnected)
            return NotFound(new ApiError("Last.fm isn’t connected."));

        return NoContent();
    }

    [HttpDelete]
    public async Task<ActionResult> DeleteLastFmConfig()
    {
        var userId = GetCurrentUserId();
        if (userId == null)
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        var deleted = await _lastFmService.DeleteConfigAsync(userId.Value);
        if (!deleted)
        {
            return NotFound(new ApiError("There are no Last.fm settings to delete."));
        }

        return NoContent();
    }
}
