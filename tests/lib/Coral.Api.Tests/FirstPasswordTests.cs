using System.Net;
using System.Security.Claims;
using Coral.Api.Controllers;
using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Auth;
using Coral.Services;
using Coral.TestProviders;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>
/// POST api/auth/changePassword for an owner made by Coral Desktop's built-in server: the first password needs no
/// current one, from any address (a headless server is set up through a proxy), and works once.
/// </summary>
public class FirstPasswordTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly ListLogger _log = new();

    private AuthController Controller(User user, string remoteAddress)
    {
        var users = new UserService(TestDatabase.Context, new PasswordHasher<User>());
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "test")),
        };
        http.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
        return new AuthController(Substitute.For<IAuthService>(), users, Substitute.For<IDeviceService>(),
            Options.Create(new ServerConfiguration()), new ServerInstance("test"), _log)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }

    private async Task<User> Owner()
    {
        var users = new UserService(TestDatabase.Context, new PasswordHasher<User>());
        return (await users.CreateOwnerWithoutPasswordAsync("jp"))!;
    }

    private async Task<User> Reload(User user)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        return await TestDatabase.Context.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
    }

    [Theory]
    [InlineData("192.168.1.20")] // the local network
    [InlineData("172.17.0.2")] // a proxy container on a Docker bridge
    [InlineData("203.0.113.7")] // a proxy on another host
    [InlineData("127.0.0.1")] // this computer, or a proxy on it
    public async Task FirstPassword_FromAnyAddress_IsSetAndLogged(string address)
    {
        var owner = await Owner();

        Assert.IsType<OkResult>(await Controller(owner, address).ChangePassword(new ChangePasswordRequest(null, "first-pass")));

        Assert.True((await Reload(owner)).HasPassword);
        Assert.Contains($"The first password for jp was set from {address}.", _log.Messages);
    }

    [Fact]
    public async Task FirstPassword_ASecondTime_NeedsTheCurrentOne()
    {
        var owner = await Owner();
        await Controller(owner, "192.168.1.20").ChangePassword(new ChangePasswordRequest(null, "first-pass"));
        owner = await Reload(owner);

        var again = await Controller(owner, "192.168.1.20").ChangePassword(new ChangePasswordRequest(null, "second-pass"));
        Assert.Equal("Current password is incorrect", Assert.IsType<ApiError>(Assert.IsType<BadRequestObjectResult>(again).Value).Error);

        var wrong = await Controller(owner, "127.0.0.1").ChangePassword(new ChangePasswordRequest("nope", "second-pass"));
        Assert.IsType<BadRequestObjectResult>(wrong);

        Assert.IsType<OkResult>(await Controller(owner, "127.0.0.1").ChangePassword(new ChangePasswordRequest("first-pass", "second-pass")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task EmptyNewPassword_IsRefused(string? newPassword)
    {
        var owner = await Owner();

        var result = await Controller(owner, "127.0.0.1").ChangePassword(new ChangePasswordRequest(null, newPassword!));

        Assert.Equal("Enter a new password.", Assert.IsType<ApiError>(Assert.IsType<BadRequestObjectResult>(result).Value).Error);
        Assert.False((await Reload(owner)).HasPassword);
    }

    private sealed class ListLogger : ILogger<AuthController>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
