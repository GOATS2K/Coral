using Microsoft.AspNetCore.Authentication;

namespace Coral.Api.Auth;

/// <summary>
/// Builds the web sign-in cookie. Production always marks it <c>Secure</c>; with <c>Auth:AllowHttpCookies</c> on (or
/// outside Production) it is <c>Secure</c> only when the request is https, directly or per <c>X-Forwarded-Proto</c>,
/// so a browser on plain http by a host name (a test server) keeps it.
/// </summary>
public sealed class AuthCookieBuilder : RequestPathBaseCookieBuilder
{
    private readonly bool _alwaysSecure;

    public AuthCookieBuilder(bool alwaysSecure)
    {
        _alwaysSecure = alwaysSecure;
    }

    public override CookieOptions Build(HttpContext context, DateTimeOffset expiresFrom)
    {
        var options = base.Build(context, expiresFrom);
        options.Secure = _alwaysSecure || IsHttps(context.Request);
        return options;
    }

    private static bool IsHttps(HttpRequest request) =>
        request.IsHttps
        || string.Equals(request.Headers["X-Forwarded-Proto"].FirstOrDefault(), "https", StringComparison.OrdinalIgnoreCase);
}
