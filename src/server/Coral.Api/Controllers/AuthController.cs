using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Coral.Dto.Mapping;
using Coral.Dto;
using Coral.Dto.Auth;
using Coral.Services;
using Coral.Services.Exceptions;
using Coral.Services.Helpers;
using Coral.Configuration.Models;
using Microsoft.Extensions.Options;
using Coral.Api.Attributes;
using Coral.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IUserService _userService;
    private readonly IDeviceService _deviceService;
    private readonly IOptions<ServerConfiguration> _serverConfiguration;
    private readonly ServerInstance _instance;
    private readonly ILogger<AuthController> _logger;

    public AuthController(IAuthService authService, IUserService userService, IDeviceService deviceService,
        IOptions<ServerConfiguration> serverConfiguration, ServerInstance instance, ILogger<AuthController> logger)
    {
        _instance = instance;
        _logger = logger;
        _serverConfiguration = serverConfiguration;
        _authService = authService;
        _userService = userService;
        _deviceService = deviceService;
    }

    [HttpGet("status")]
    [SkipSessionValidation]
    public async Task<ActionResult<AuthStatusResponse>> GetStatus()
    {
        var requiresSetup = await _userService.IsFirstUserAsync();
        var localSignIn = !requiresSetup && DecideLocalSignIn().Allowed;

        // Check if user has a valid session (not just a valid cookie)
        var isAuthenticated = false;
        if (User.Identity?.IsAuthenticated != true) 
            return Ok(new AuthStatusResponse(requiresSetup, isAuthenticated, localSignIn, _instance.Id));
        
        var deviceIdClaim = User.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value;
        var tokenIdClaim = User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value
                           ?? User.FindFirst(AuthConstants.ClaimTypes.TokenId)?.Value;

        if (!Guid.TryParse(deviceIdClaim, out var deviceId) ||
            !Guid.TryParse(tokenIdClaim, out var tokenId))
            return Ok(new AuthStatusResponse(requiresSetup, isAuthenticated, localSignIn, _instance.Id));
        
        var result = await _authService.ValidateAndExtendSessionAsync(deviceId, tokenId);
        isAuthenticated = result.IsValid;

        return Ok(new AuthStatusResponse(requiresSetup, isAuthenticated, localSignIn, _instance.Id));
    }

    [HttpPost("local")]
    [AllowAnonymous]
    [SkipSessionValidation]
    [EndpointSummary("Sign in without a password, from this machine or the local network.")]
    [EndpointDescription(
        "For clients connecting from this machine, a private network (10/8, 172.16/12, 192.168/16, link-local, "
        + "IPv6 unique local) or Tailscale (100.64/10): signs in as the server's owner (its first admin) and answers "
        + "like login. GET /api/auth/status says whether it's available (localSignInAvailable). The request must "
        + "name the server by its local IP address, localhost or a trusted host name (Auth:TrustedHostNames), and a browser "
        + "page must be on this machine, on the server's own address or a trusted origin (Auth:TrustedOrigins). "
        + "403 when any of that fails or the server turned it off (Auth:LocalNetworkSignIn); 409 before setup.")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<LoginResponse>> LocalLogin([FromBody] LocalLoginRequest request)
    {
        var decision = DecideLocalSignIn();
        if (!decision.Allowed)
            return StatusCode(StatusCodes.Status403Forbidden, new ApiError(decision.Refusal!));

        var result = await _authService.LocalLoginAsync(request);
        if (result == null)
            return Conflict(new ApiError("Set up Coral first"));

        var userDto = DtoMapper.ToUserDto(result.User);
        if (IsWebClient(request.Device))
        {
            await SignInWithCookieAsync(result);
            return Ok(new LoginResponse(null, result.Device.Id, userDto));
        }

        return Ok(new LoginResponse(result.Token, result.Device.Id, userDto, result.RefreshToken));
    }

    private LocalSignInDecision DecideLocalSignIn() =>
        LocalSignInPolicy.Decide(
            new LocalSignInRequest(
                HttpContext.Connection.RemoteIpAddress,
                Request.ForwardedFor(),
                Request.Host.Host,
                Request.Host.Value ?? "",
                Request.Headers.Origin.FirstOrDefault()),
            _serverConfiguration.Value.Auth);

    [HttpPost("register")]
    [SkipSessionValidation]
    public async Task<ActionResult<LoginResponse>> Register([FromBody] RegisterRequest request)
    {
        // Only allow registration if no users exist or the request is authenticated
        var isFirstUser = await _userService.IsFirstUserAsync();
        if (!isFirstUser && User.Identity?.IsAuthenticated != true)
        {
            return Forbid();
        }

        AuthResult? result;
        try
        {
            result = await _authService.RegisterAsync(request);
        }
        catch (InvalidUsernameException)
        {
            return BadRequest(new ApiError("Username must contain only letters, numbers, dashes, and underscores"));
        }

        if (result == null)
        {
            return BadRequest(new ApiError("Username already exists"));
        }

        var userDto = DtoMapper.ToUserDto(result.User);

        // For web clients, use cookie authentication
        if (IsWebClient(request.Device))
        {
            await SignInWithCookieAsync(result);
            return Ok(new LoginResponse(null, result.Device.Id, userDto));
        }

        // For native clients, return JWT and refresh token in body
        return Ok(new LoginResponse(result.Token, result.Device.Id, userDto, result.RefreshToken));
    }

    [HttpPost("login")]
    [SkipSessionValidation]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request)
    {
        var result = await _authService.LoginAsync(request);
        if (result == null)
        {
            return Unauthorized(new ApiError("Invalid username or password"));
        }

        var userDto = DtoMapper.ToUserDto(result.User);

        // For web clients, use cookie authentication
        if (IsWebClient(request.Device))
        {
            await SignInWithCookieAsync(result);
            return Ok(new LoginResponse(null, result.Device.Id, userDto));
        }

        // For native clients, return JWT and refresh token in body
        return Ok(new LoginResponse(result.Token, result.Device.Id, userDto, result.RefreshToken));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [SkipSessionValidation]
    [EndpointSummary("Trades a native client's refresh token for a new access token.")]
    [EndpointDescription(
        "Native clients get a refreshToken at login. Access tokens last an hour; on a 401, call this and retry. "
        + "The refresh token has no expiry and can be used any number of times: it stops working only when its "
        + "session ends (logout, a sign-out from Sessions, or a password change on another device). "
        + "401 means the session has ended and the user must sign in again.")]
    [ProducesResponseType<RefreshResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<RefreshResponse>> Refresh([FromBody] RefreshRequest request)
    {
        var result = await _authService.RefreshAsync(request.RefreshToken);
        return result != null
            ? Ok(result)
            : Unauthorized(new ApiError("This session has been signed out. Sign in again."));
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var deviceIdClaim = User.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value;
        // As SessionAuthMiddleware reads it: jti in a JWT, Coral's own claim in the cookie
        var tokenIdClaim = User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value
            ?? User.FindFirst(AuthConstants.ClaimTypes.TokenId)?.Value;
        // The browser signed in again before this sign-out ran: its cookie is the new session's, so it stays.
        if (Guid.TryParse(deviceIdClaim, out var deviceId) && Guid.TryParse(tokenIdClaim, out var tokenId)
            && !await _authService.LogoutAsync(deviceId, tokenId))
            return NoContent();

        // Sign out from cookie authentication
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserDto>> GetCurrentUser()
    {
        // Try standard JWT claim first, fall back to ClaimTypes.NameIdentifier for cookie auth
        var userIdClaim = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        var user = await _userService.GetUserByIdAsync(userId);
        if (user == null)
        {
            return NotFound(new ApiError("User not found."));
        }

        return Ok(DtoMapper.ToUserDto(user));
    }

    [HttpPost("changePassword")]
    [Authorize]
    [EndpointDescription(
        "A user with a password gives currentPassword. Other sessions then end. A user with no password sets the "
        + "first one without currentPassword. This works once, from any address. Other sessions stay signed in.")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var userIdClaim = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        if (string.IsNullOrEmpty(request.NewPassword))
        {
            return BadRequest(new ApiError("Enter a new password."));
        }

        // The first password: no current one to give. Local sign-in lets anyone on the local network sign in as the
        // owner, so this is logged with the address it came from.
        if (await _userService.GetUserByIdAsync(userId) is { HasPassword: false } user
            && await _userService.SetFirstPasswordAsync(userId, request.NewPassword))
        {
            _logger.LogInformation("The first password for {Username} was set from {Address}.",
                user.Username, HttpContext.Connection.RemoteIpAddress);
            return Ok();
        }

        var success = await _userService.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword);
        if (!success)
        {
            return BadRequest(new ApiError("Current password is incorrect"));
        }

        // every other session of this user ends; this device stays signed in
        if (Guid.TryParse(User.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value, out var deviceId))
        {
            await _deviceService.DeleteOtherDevicesAsync(userId, deviceId);
        }

        return Ok();
    }

    private bool IsWebClient(DeviceInfo device)
    {
        // Web and Electron both run in browser context and use cookies
        return device.Type is Database.Models.DeviceType.Web or Database.Models.DeviceType.Electron;
    }

    private async Task SignInWithCookieAsync(AuthResult authResult)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, authResult.User.Id.ToString()),
            new(ClaimTypes.Name, authResult.User.Username),
            new(ClaimTypes.Role, authResult.User.Role.ToString()),
            new(AuthConstants.ClaimTypes.DeviceId, authResult.Device.Id.ToString()),
            new(AuthConstants.ClaimTypes.TokenId, authResult.Device.TokenId!.Value.ToString())
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var authProperties = new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = authResult.Device.SessionExpiresAt
        };

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authProperties);
    }
}
