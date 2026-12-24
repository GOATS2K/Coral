using System.Net;
using Coral.Configuration.Models;
using Coral.Services.Helpers;
using Xunit;

namespace Coral.Services.Tests;

public class LocalSignInPolicyTests
{
    private static readonly IPAddress Lan = IPAddress.Parse("192.168.1.20");

    private static LocalSignInDecision Decide(string authority, string? origin, IPAddress? from = null, AuthSettings? settings = null,
        params string[] forwardedFor)
    {
        var host = authority.StartsWith('[') ? authority[..(authority.IndexOf(']') + 1)] : authority.Split(':')[0];
        return LocalSignInPolicy.Decide(new LocalSignInRequest(from ?? Lan, forwardedFor, host, authority, origin), settings ?? new AuthSettings());
    }

    [Theory]
    [InlineData("192.168.1.5:5031", null)]                                 // app, by IP
    [InlineData("localhost:5031", null)]
    [InlineData("[fd7a:115c:a1e0::1]:5031", null)]                         // Tailscale IPv6
    [InlineData("192.168.1.5:5031", "http://192.168.1.5:5031")]           // web client served by the server
    [InlineData("192.168.1.5:5031", "http://localhost:8081")]             // dev web client on this machine
    [InlineData("192.168.1.5:5031", "http://127.0.0.1:3000")]
    public void Allowed(string authority, string? origin)
    {
        Assert.True(Decide(authority, origin).Allowed);
    }

    [Theory]
    [InlineData("192.168.1.5:5031", "https://evil.example")]              // any site, in a browser on the network
    [InlineData("192.168.1.5:5031", "null")]                              // sandboxed frame
    [InlineData("192.168.1.5:5031", "http://192.168.1.5:8080")]           // another app on the same machine
    [InlineData("192.168.1.5:5031", "http://192.168.1.99:5031")]          // another machine on the network
    [InlineData("evil.example:5031", "http://evil.example:5031")]         // DNS rebinding: same origin, foreign name
    [InlineData("evil.example:5031", null)]
    [InlineData("8.8.4.4:5031", null)]                                     // the router's public address
    public void Refused(string authority, string? origin)
    {
        Assert.False(Decide(authority, origin).Allowed);
    }

    [Fact]
    public void NotLocal_IsRefused_EvenWithoutAnOrigin()
    {
        Assert.False(Decide("192.168.1.5:5031", null, IPAddress.Parse("8.8.8.8")).Allowed);
    }

    [Theory]
    [InlineData("8.8.8.8", false)]
    [InlineData("192.168.1.20", true)]
    [InlineData("192.168.1.20:51000", true)]
    [InlineData("192.168.1.20, 8.8.8.8", false)]                           // the client forged the first one
    [InlineData("unknown", false)]
    public void BehindAProxyOnThisMachine_TheForwardedClientDecides(string forwardedFor, bool allowed)
    {
        // nginx sends its own upstream as the Host unless told otherwise
        Assert.Equal(allowed, Decide("127.0.0.1:5031", null, IPAddress.Loopback, forwardedFor: forwardedFor).Allowed);
    }

    [Fact]
    public void TurnedOff_IsRefused()
    {
        Assert.False(Decide("localhost:5031", null, IPAddress.Loopback, new AuthSettings { LocalNetworkSignIn = false }).Allowed);
    }

    [Fact]
    public void TrustedHostNamesAndOrigins_AreAllowed()
    {
        var settings = new AuthSettings
        {
            TrustedHostNames = ["saturn.tailnet.ts.net"],
            TrustedOrigins = ["https://coral.example.com"],
        };

        Assert.True(Decide("saturn.tailnet.ts.net:5031", "http://saturn.tailnet.ts.net:5031", settings: settings).Allowed);
        Assert.True(Decide("192.168.1.5:5031", "https://coral.example.com", settings: settings).Allowed);
        Assert.False(Decide("192.168.1.5:5031", "http://coral.example.com", settings: settings).Allowed);   // scheme differs
    }
}
