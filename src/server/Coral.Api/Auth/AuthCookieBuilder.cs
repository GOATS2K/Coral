using System.Net;
using Coral.Services.Helpers;
using Microsoft.AspNetCore.Authentication;

namespace Coral.Api.Auth;

/// <summary>
/// Builds the web sign-in cookie. An https request (directly or per <c>X-Forwarded-Proto</c>) always gets a
/// <c>Secure</c> cookie. A browser drops a <c>Secure</c> cookie on plain http, so on plain http it is left off for
/// clients on the local network (<see cref="LocalNetwork"/>). Other clients get it only with
/// <c>Auth:AllowHttpCookies</c> on, or outside Production.
/// </summary>
public sealed class AuthCookieBuilder : RequestPathBaseCookieBuilder
{
    private readonly bool _allowHttpFromAnywhere;

    public AuthCookieBuilder(bool allowHttpFromAnywhere)
    {
        _allowHttpFromAnywhere = allowHttpFromAnywhere;
    }

    public override CookieOptions Build(HttpContext context, DateTimeOffset expiresFrom)
    {
        var options = base.Build(context, expiresFrom);
        options.Secure = IsHttps(context.Request) || !(_allowHttpFromAnywhere || IsLocalClient(context));
        return options;
    }

    private static bool IsHttps(HttpRequest request) =>
        request.IsHttps
        || string.Equals(request.Headers["X-Forwarded-Proto"].FirstOrDefault(), "https", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Behind a reverse proxy the connection comes from the proxy, so every address in <c>X-Forwarded-For</c> must be
    /// local too. A client that forges the header can only make its own cookie stricter.
    /// </summary>
    private static bool IsLocalClient(HttpContext context)
    {
        if (!LocalNetwork.IsLocal(context.Connection.RemoteIpAddress))
            return false;

        return context.Request.Headers["X-Forwarded-For"]
            .SelectMany(header => (header ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .All(IsLocalAddress);
    }

    // Some proxies add the port: "192.168.1.20:51000" or "[fd00::1]:51000"
    private static bool IsLocalAddress(string value) =>
        (IPAddress.TryParse(value, out var address) && LocalNetwork.IsLocal(address))
        || (IPEndPoint.TryParse(value, out var endpoint) && LocalNetwork.IsLocal(endpoint.Address));
}
