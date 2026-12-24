using System.Security.Claims;
using Coral.Api.Controllers;
using Coral.Configuration.Models;
using Coral.Dto.Auth;
using Coral.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>
/// POST api/auth/logout clears the cookie only when it ended the session it was sent for: a slow one that runs after
/// the browser signed in again leaves the new session's cookie.
/// </summary>
public class SlowLogoutTests
{
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Logout_ClearsTheCookie_OnlyWithItsSession(bool ended, int cleared)
    {
        var device = Guid.NewGuid();
        var token = Guid.NewGuid();
        var auth = Substitute.For<IAuthService>();
        auth.LogoutAsync(device, token).Returns(ended);
        var cookies = Substitute.For<IAuthenticationService>();
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(cookies).BuildServiceProvider(),
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(AuthConstants.ClaimTypes.DeviceId, device.ToString()),
                new Claim(AuthConstants.ClaimTypes.TokenId, token.ToString()),
            ], "test")),
        };
        var controller = new AuthController(auth, Substitute.For<IUserService>(), Substitute.For<IDeviceService>(),
            Options.Create(new ServerConfiguration()), new ServerInstance("test"), NullLogger<AuthController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };

        Assert.IsType<NoContentResult>(await controller.Logout());

        await auth.Received(1).LogoutAsync(device, token);
        await cookies.Received(cleared).SignOutAsync(http, CookieAuthenticationDefaults.AuthenticationScheme, Arg.Any<AuthenticationProperties?>());
    }
}
