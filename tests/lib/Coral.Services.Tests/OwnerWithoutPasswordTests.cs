using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Dto.Auth;
using Coral.TestProviders;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using OS = Coral.Database.Models.OperatingSystem;

namespace Coral.Services.Tests;

/// <summary>The owner Coral Desktop's built-in server makes on first start: no password until they set one.</summary>
public class OwnerWithoutPasswordTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly IPasswordHasher<User> _passwordHasher = new PasswordHasher<User>();
    private readonly ISessionCacheService _sessionCache = new SessionCacheService(
        new MemoryCache(new MemoryCacheOptions()), NullLogger<SessionCacheService>.Instance);

    private IUserService UserService => new UserService(TestDatabase.Context, _passwordHasher);

    private IAuthService AuthService => new AuthService(TestDatabase.Context, UserService,
        Options.Create(new ServerConfiguration
        {
            Jwt = new JwtSettings { Secret = Convert.ToBase64String(new byte[32]), SessionExpirationDays = 30 },
        }),
        _sessionCache);

    private static LocalLoginRequest Desktop() => new(new DeviceInfo("Coral Desktop", DeviceType.Native, OS.Linux));

    [Theory]
    [InlineData("jp", "jp")]
    [InlineData("john_smith-2", "john_smith-2")]
    [InlineData("John Smith", "admin")]
    [InlineData("jp.glattetre", "admin")]
    [InlineData("José", "admin")]
    [InlineData("DOMAIN\\jp", "admin")]
    [InlineData("", "admin")]
    [InlineData(null, "admin")]
    public void OwnerName_IsTheOsUserNameOnlyWhenTheUsernameRuleTakesItAsItIs(string? osUserName, string expected)
    {
        Assert.Equal(expected, OwnerName.From(osUserName));
    }

    [Fact]
    public async Task OwnerLogin_WithNoUsers_MakesAnAdminWithoutAPassword()
    {
        var result = await AuthService.OwnerLoginAsync(Desktop(), "jp");

        Assert.Equal("jp", result.User.Username);
        Assert.Equal(UserRole.Admin, result.User.Role);
        Assert.False(result.User.HasPassword);
        Assert.NotEmpty(result.Token);
        Assert.NotNull(result.RefreshToken);
    }

    [Fact]
    public async Task OwnerLogin_Twice_SignsInTheSameOwner()
    {
        var first = await AuthService.OwnerLoginAsync(Desktop(), "jp");
        var second = await AuthService.OwnerLoginAsync(Desktop() with { DeviceId = first.Device.Id }, "other");

        Assert.Equal(first.User.Id, second.User.Id);
        Assert.Equal(first.Device.Id, second.Device.Id);
        Assert.Single(await UserService.GetUsersAsync());
    }

    [Fact]
    public async Task OwnerLogin_OnAServerWithAnOwner_SignsInAsThatOwner()
    {
        var owner = await UserService.CreateUserAsync("owner", "secret123");

        var result = await AuthService.OwnerLoginAsync(Desktop(), "jp");

        Assert.Equal(owner.Id, result.User.Id);
        Assert.True(result.User.HasPassword);
    }

    [Fact]
    public async Task OwnerLogin_WhenAnotherCallMadeTheOwnerFirst_SignsInAsThem()
    {
        await UserService.CreateOwnerWithoutPasswordAsync("jp");

        Assert.Null(await UserService.CreateOwnerWithoutPasswordAsync("jp"));
        var result = await AuthService.OwnerLoginAsync(Desktop(), "jp");
        Assert.Equal("jp", result.User.Username);
    }

    [Theory]
    [InlineData("")]
    [InlineData("anything")]
    public async Task Login_ForAUserWithoutAPassword_AlwaysFails(string password)
    {
        var owner = await UserService.CreateOwnerWithoutPasswordAsync("jp");

        Assert.Equal(PasswordVerificationResult.Failed, UserService.ValidatePassword(owner!, password));
        Assert.Null(await AuthService.LoginAsync(new LoginRequest("jp", password, Desktop().Device)));
    }

    [Fact]
    public async Task FirstPassword_IsSetOnce_ThenTheCurrentOneIsNeeded()
    {
        var owner = await UserService.CreateOwnerWithoutPasswordAsync("jp");

        Assert.True(await UserService.SetFirstPasswordAsync(owner!.Id, "first-pass"));
        Assert.False(await UserService.SetFirstPasswordAsync(owner.Id, "second-pass"));
        Assert.False(await UserService.ChangePasswordAsync(owner.Id, null, "third-pass"));

        TestDatabase.Context.ChangeTracker.Clear();
        Assert.NotNull(await AuthService.LoginAsync(new LoginRequest("jp", "first-pass", Desktop().Device)));
        Assert.True(await UserService.ChangePasswordAsync(owner.Id, "first-pass", "fourth-pass"));
    }

    [Fact]
    public async Task FirstPassword_ForAUserWithAPassword_IsRefused()
    {
        var owner = await UserService.CreateUserAsync("owner", "secret123");

        Assert.False(await UserService.SetFirstPasswordAsync(owner.Id, "new-pass"));
    }
}
