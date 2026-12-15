using System.Security.Claims;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Coral.Api;

/// <summary>
/// Lets only admins through. The role is read from the database on each request, not from the token,
/// so a role change applies straight away instead of at the user's next sign-in.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class AdminOnlyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            // [Authorize] answers unauthenticated requests
            return;
        }

        var userIdClaim = context.HttpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            context.Result = new UnauthorizedObjectResult(new ApiError("Your sign-in isn’t valid. Sign in again."));
            return;
        }

        var userService = context.HttpContext.RequestServices.GetRequiredService<IUserService>();
        var user = await userService.GetUserByIdAsync(userId);
        if (user?.Role != UserRole.Admin)
        {
            context.Result = new ObjectResult(new ApiError("Only admins can do this.")) { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}
