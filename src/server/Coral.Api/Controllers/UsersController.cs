using Coral.Dto.Mapping;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Auth;
using Coral.Services;
using Coral.Services.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

public record CreateUserRequest(string Username, string Password, UserRole Role);

public record SetUserRoleRequest(UserRole Role);

/// <summary>User management. Admins only.</summary>
[Route("api/users")]
[ApiController]
[Authorize]
[AdminOnly]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly LibraryHubAdmins _hubAdmins;

    public UsersController(IUserService userService, LibraryHubAdmins hubAdmins)
    {
        _userService = userService;
        _hubAdmins = hubAdmins;
    }

    [HttpGet]
    [EndpointSummary("Every user, with their role, by username.")]
    [ProducesResponseType<List<UserDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<UserDto>>> GetUsers()
    {
        var users = await _userService.GetUsersAsync();
        return Ok(DtoMapper.ToUserDtos(users));
    }

    [HttpPost]
    [EndpointSummary("Adds a user. They sign in with this username and password on their own devices.")]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> CreateUser([FromBody] CreateUserRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new ApiError("Password can't be empty."));
        }

        if (await _userService.GetUserByUsernameAsync(request.Username) != null)
        {
            return Conflict(new ApiError("Username already exists."));
        }

        try
        {
            var user = await _userService.CreateUserAsync(request.Username, request.Password, request.Role);
            return StatusCode(StatusCodes.Status201Created, DtoMapper.ToUserDto(user));
        }
        catch (InvalidUsernameException)
        {
            return BadRequest(new ApiError("Username must contain only letters, numbers, dashes, and underscores"));
        }
    }

    [HttpPut("{userId}/role")]
    [EndpointSummary("Changes a user's role. Takes effect on their next request.")]
    [EndpointDescription("409 when it would demote the last admin.")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> SetUserRole(Guid userId, [FromBody] SetUserRoleRequest request)
    {
        var outcome = await _userService.SetRoleAsync(userId, request.Role);
        if (outcome == SetRoleOutcome.Updated) _hubAdmins.RoleChanged(userId, request.Role == UserRole.Admin);
        return outcome switch
        {
            SetRoleOutcome.NotFound => NotFound(new ApiError("User not found.")),
            SetRoleOutcome.LastAdmin => Conflict(new ApiError("There must be at least one admin.")),
            _ => Ok(DtoMapper.ToUserDto(await _userService.GetUserByIdAsync(userId))),
        };
    }
}
