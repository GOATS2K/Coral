using System.Security.Claims;
using Coral.Database;

namespace Coral.Api;

/// <summary>The request's signed-in user (also in SignalR hub calls), from the user id claim.</summary>
public class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? Id =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
}
