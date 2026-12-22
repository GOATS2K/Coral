using System.Net;
using Coral.Api.Auth;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>
/// The sign-in cookie's Secure flag: on for https, off on plain http for clients on the local network. A browser drops
/// a Secure cookie on plain http.
/// </summary>
public class AuthCookieBuilderTests
{
    private const string Local = "192.168.1.20";
    private const string Public = "203.0.113.7";

    private static bool IsSecure(string scheme, string? remote, string? forwardedProto = null,
        string? forwardedFor = null, bool allowHttpFromAnywhere = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Connection.RemoteIpAddress = remote == null ? null : IPAddress.Parse(remote);
        if (forwardedProto != null)
            context.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
        if (forwardedFor != null)
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        var builder = new AuthCookieBuilder(allowHttpFromAnywhere) { Name = "coral", HttpOnly = true };
        return builder.Build(context, DateTimeOffset.UtcNow).Secure;
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("192.168.1.20")]
    [InlineData("::ffff:192.168.1.20")]
    [InlineData("10.0.0.5")]
    [InlineData("172.17.0.1")]
    [InlineData("100.100.1.2")]
    [InlineData("fd00::1")]
    public void PlainHttp_LocalClient_IsNotSecure(string remote) =>
        Assert.False(IsSecure("http", remote));

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("::ffff:203.0.113.7")]
    [InlineData("2001:db8::1")]
    [InlineData(null)]
    public void PlainHttp_OtherClient_IsSecure(string? remote) =>
        Assert.True(IsSecure("http", remote));

    [Theory]
    [InlineData(Local)]
    [InlineData(Public)]
    public void Https_IsSecure(string remote) =>
        Assert.True(IsSecure("https", remote));

    [Theory]
    [InlineData("https")]
    [InlineData("HTTPS")]
    public void ForwardedHttps_LocalProxy_IsSecure(string proto) =>
        Assert.True(IsSecure("http", Local, proto, Local));

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("203.0.113.7:51000")]
    [InlineData("203.0.113.7, 192.168.1.2")]
    [InlineData("192.168.1.2, 203.0.113.7")]
    [InlineData("unknown")]
    public void PlainHttp_LocalProxyForOtherClient_IsSecure(string forwardedFor) =>
        Assert.True(IsSecure("http", Local, "http", forwardedFor));

    [Theory]
    [InlineData("192.168.1.30")]
    [InlineData("192.168.1.30:51000")]
    [InlineData("[fd00::1]:51000")]
    [InlineData("fd00::1, 10.0.0.2")]
    public void PlainHttp_LocalProxyForLocalClient_IsNotSecure(string forwardedFor) =>
        Assert.False(IsSecure("http", Local, "http", forwardedFor));

    [Fact]
    public void PlainHttp_ForwardedLocalAddressFromOtherClient_IsSecure() =>
        Assert.True(IsSecure("http", Public, "http", Local));

    [Fact]
    public void AllowHttpFromAnywhere_PlainHttp_IsNotSecure() =>
        Assert.False(IsSecure("http", Public, allowHttpFromAnywhere: true));

    [Fact]
    public void AllowHttpFromAnywhere_Https_IsSecure() =>
        Assert.True(IsSecure("https", Public, allowHttpFromAnywhere: true));

    [Fact]
    public void AllowHttpFromAnywhere_ForwardedHttps_IsSecure() =>
        Assert.True(IsSecure("http", Public, "https", allowHttpFromAnywhere: true));
}
