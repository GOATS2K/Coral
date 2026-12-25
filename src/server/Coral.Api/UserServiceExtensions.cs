using System.Security.Claims;
using Coral.Database.Models;
using Coral.Services;

namespace Coral.Api;

public static class UserServiceExtensions
{
    /// <summary>
    /// Whether the signed-in user is an admin now: the role comes from the database, as for <see cref="AdminOnlyAttribute"/>.
    /// </summary>
    public static async Task<bool> IsAdmin(this IUserService users, ClaimsPrincipal? user) =>
        Guid.TryParse(user?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id)
        && (await users.GetUserByIdAsync(id))?.Role == UserRole.Admin;
}
