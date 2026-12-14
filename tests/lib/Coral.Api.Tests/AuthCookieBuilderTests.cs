using Coral.Api.Auth;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>The sign-in cookie's Secure flag: always in Production by default, else only for https requests.</summary>
public class AuthCookieBuilderTests
{
    private static bool IsSecure(bool alwaysSecure, string scheme, string? forwardedProto = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        if (forwardedProto != null)
            context.Request.Headers["X-Forwarded-Proto"] = forwardedProto;
        var builder = new AuthCookieBuilder(alwaysSecure) { Name = "coral", HttpOnly = true };
        return builder.Build(context, DateTimeOffset.UtcNow).Secure;
    }

    [Theory]
    [InlineData("http")]
    [InlineData("https")]
    public void ProductionDefault_IsAlwaysSecure(string scheme) =>
        Assert.True(IsSecure(alwaysSecure: true, scheme));

    [Fact]
    public void AllowHttpCookies_PlainHttp_IsNotSecure() =>
        Assert.False(IsSecure(alwaysSecure: false, "http"));

    [Fact]
    public void AllowHttpCookies_Https_IsSecure() =>
        Assert.True(IsSecure(alwaysSecure: false, "https"));

    [Theory]
    [InlineData("https")]
    [InlineData("HTTPS")]
    public void AllowHttpCookies_ForwardedHttps_IsSecure(string proto) =>
        Assert.True(IsSecure(alwaysSecure: false, "http", proto));

    [Fact]
    public void AllowHttpCookies_ForwardedHttp_IsNotSecure() =>
        Assert.False(IsSecure(alwaysSecure: false, "http", "http"));

}
