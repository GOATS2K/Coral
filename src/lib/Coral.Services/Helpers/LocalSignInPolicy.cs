using System.Net;
using Coral.Configuration.Models;

namespace Coral.Services.Helpers;

/// <param name="RemoteAddress">The connection's own address.</param>
/// <param name="ForwardedFor">The client addresses a reverse proxy added (<see cref="LocalNetwork.ForwardedForHeaders"/>).</param>
/// <param name="Host">The Host header's host name, without the port.</param>
/// <param name="Authority">The Host header as sent: host name and port, if any.</param>
/// <param name="Origin">The Origin header, if the request has one.</param>
public record LocalSignInRequest(IPAddress? RemoteAddress, IEnumerable<string?> ForwardedFor, string Host, string Authority, string? Origin);

/// <param name="Refusal">Why the client can't sign in without a password; null when it can.</param>
public record LocalSignInDecision(string? Refusal)
{
    public bool Allowed => Refusal == null;
}

/// <summary>
/// Who may sign in without a password. Being on the local network is not enough on its own: a web page from any
/// site, open in a browser on that network, could otherwise sign in and read the owner's token. So:
/// - the client must connect from a local address (<see cref="LocalNetwork"/>), also when a reverse proxy forwards it;
/// - the request must name the server by a local IP address, localhost or a trusted host name, which stops DNS rebinding
///   (an attacker's domain pointed at this server, so its pages count as the server's own);
/// - a browser request (one with an Origin) must come from a page on this machine, on this server's own address,
///   or on a trusted origin. Apps and the embedded desktop server send no Origin.
/// </summary>
public static class LocalSignInPolicy
{
    public static LocalSignInDecision Decide(LocalSignInRequest request, AuthSettings settings)
    {
        if (!settings.LocalNetworkSignIn)
            return new("This server doesn't allow signing in without a password");
        if (!LocalNetwork.IsLocalClient(request.RemoteAddress, request.ForwardedFor))
            return new("Signing in without a password is only possible from this machine or the local network");
        if (!IsTrustedHost(request.Host, settings))
            return new($"To sign in without a password, open Coral by its local IP address, or add {request.Host} to Auth:TrustedHostNames.");
        if (!IsTrustedOrigin(request, settings))
            return new($"Web pages from {request.Origin} can’t sign in without a password. To allow it, add {request.Origin} to Auth:TrustedOrigins.");
        return new((string?)null);
    }

    private static bool IsTrustedHost(string host, AuthSettings settings) =>
        (IPAddress.TryParse(host.Trim('[', ']'), out var address) && LocalNetwork.IsLocal(address))
        || IsLocalhost(host)
        || settings.TrustedHostNames.Any(name => string.Equals(name, host, StringComparison.OrdinalIgnoreCase));

    private static bool IsTrustedOrigin(LocalSignInRequest request, AuthSettings settings)
    {
        if (string.IsNullOrEmpty(request.Origin))
            return true;
        // "null" (sandboxed frames, file pages) and anything else that isn't a URL is refused
        if (!Uri.TryCreate(request.Origin, UriKind.Absolute, out var origin) || origin.Scheme is not ("http" or "https"))
            return false;

        if (IsLocalhost(origin.Host) || (IPAddress.TryParse(origin.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip)))
            return true;
        if (string.Equals(origin.Authority, request.Authority, StringComparison.OrdinalIgnoreCase))
            return true;
        return settings.TrustedOrigins.Any(trusted =>
            Uri.TryCreate(trusted, UriKind.Absolute, out var t)
            && string.Equals(t.Scheme, origin.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(t.Authority, origin.Authority, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsLocalhost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
}
