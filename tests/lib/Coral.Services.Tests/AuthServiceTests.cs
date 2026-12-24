using System.IdentityModel.Tokens.Jwt;
using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Dto.Auth;
using Coral.TestProviders;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using OS = Coral.Database.Models.OperatingSystem;

namespace Coral.Services.Tests;

public class AuthServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly IPasswordHasher<User> _passwordHasher = new PasswordHasher<User>();
    private readonly ISessionCacheService _sessionCache = new SessionCacheService(
        new MemoryCache(new MemoryCacheOptions()),
        NullLogger<SessionCacheService>.Instance);

    private static readonly JwtSettings TestJwtSettings = new()
    {
        Secret = Convert.ToBase64String(new byte[32]), // 256-bit key
        SessionExpirationDays = 30
    };

    private IUserService UserService => new UserService(
        TestDatabase.Context,
        _passwordHasher);

    private IAuthService AuthService => new AuthService(
        TestDatabase.Context,
        UserService,
        Options.Create(new ServerConfiguration { Jwt = TestJwtSettings }),
        _sessionCache);

    private static DeviceInfo CreateDeviceInfo(string name = "Test Device") =>
        new(name, DeviceType.Web, OS.Windows);

    [Fact]
    public async Task RegisterAsync_NewUser_CreatesUserAndReturnsAuthResult()
    {
        // arrange
        var request = new RegisterRequest("newuser", "password123", CreateDeviceInfo());

        // act
        var result = await AuthService.RegisterAsync(request);

        // assert
        Assert.NotNull(result);
        Assert.Equal(request.Username, result.User.Username);
        Assert.NotNull(result.Device);
        Assert.NotEmpty(result.Token);
    }

    [Fact]
    public async Task RegisterAsync_ExistingUsername_ReturnsNull()
    {
        // arrange
        var username = "existinguser";
        await UserService.CreateUserAsync(username, "password123");

        var request = new RegisterRequest(username, "differentpassword", CreateDeviceInfo());

        // act
        var result = await AuthService.RegisterAsync(request);

        // assert
        Assert.Null(result);
    }

    [Fact]
    public async Task LoginAsync_ValidCredentials_ReturnsAuthResult()
    {
        // arrange
        var username = "loginuser";
        var password = "password123";
        await UserService.CreateUserAsync(username, password);

        var request = new LoginRequest(username, password, CreateDeviceInfo());

        // act
        var result = await AuthService.LoginAsync(request);

        // assert
        Assert.NotNull(result);
        Assert.Equal(username, result.User.Username);
        Assert.NotNull(result.Device);
        Assert.NotEmpty(result.Token);
    }

    [Fact]
    public async Task LoginAsync_InvalidUsername_ReturnsNull()
    {
        // arrange
        var request = new LoginRequest("nonexistent", "password123", CreateDeviceInfo());

        // act
        var result = await AuthService.LoginAsync(request);

        // assert
        Assert.Null(result);
    }

    [Fact]
    public async Task LoginAsync_InvalidPassword_ReturnsNull()
    {
        // arrange
        var username = "testuser";
        await UserService.CreateUserAsync(username, "correctpassword");

        var request = new LoginRequest(username, "wrongpassword", CreateDeviceInfo());

        // act
        var result = await AuthService.LoginAsync(request);

        // assert
        Assert.Null(result);
    }

    [Fact]
    public async Task LoginAsync_ExistingDevice_ReusesDevice()
    {
        // arrange
        var username = "deviceuser";
        var password = "password123";
        await UserService.CreateUserAsync(username, password);

        var firstLogin = await AuthService.LoginAsync(
            new LoginRequest(username, password, CreateDeviceInfo("First Login")));

        // act
        var secondLogin = await AuthService.LoginAsync(
            new LoginRequest(username, password, CreateDeviceInfo("Second Login"), firstLogin!.Device.Id));

        // assert
        Assert.NotNull(secondLogin);
        Assert.Equal(firstLogin.Device.Id, secondLogin.Device.Id);
        Assert.Equal("Second Login", secondLogin.Device.Name); // Device info updated
    }

    [Fact]
    public async Task LoginAsync_AgainOnAKnownDevice_NewTokenIsValidAtOnce_OldTokenIsRefused()
    {
        await UserService.CreateUserAsync("againuser", "password123");
        var first = await AuthService.LoginAsync(new LoginRequest("againuser", "password123", CreateDeviceInfo()));
        var deviceId = first!.Device.Id;
        var oldTokenId = first.Device.TokenId!.Value;
        Assert.True((await AuthService.ValidateAndExtendSessionAsync(deviceId, oldTokenId)).IsValid); // cached

        var second = await AuthService.LoginAsync(
            new LoginRequest("againuser", "password123", CreateDeviceInfo(), deviceId));
        var newTokenId = second!.Device.TokenId!.Value;

        Assert.NotEqual(oldTokenId, newTokenId);
        Assert.True((await AuthService.ValidateAndExtendSessionAsync(deviceId, newTokenId)).IsValid);
        Assert.False((await AuthService.ValidateAndExtendSessionAsync(deviceId, oldTokenId)).IsValid);
        Assert.True((await AuthService.ValidateAndExtendSessionAsync(deviceId, newTokenId)).IsValid);
    }

    [Fact]
    public async Task LocalLoginAsync_AgainOnAKnownDevice_NewTokenIsValidAtOnce_OldTokenIsRefused()
    {
        await UserService.CreateUserAsync("localagain", "password123");
        var first = await AuthService.LocalLoginAsync(new LocalLoginRequest(CreateDeviceInfo()));
        var deviceId = first!.Device.Id;
        var oldTokenId = first.Device.TokenId!.Value;
        Assert.True((await AuthService.ValidateAndExtendSessionAsync(deviceId, oldTokenId)).IsValid); // cached

        var second = await AuthService.LocalLoginAsync(new LocalLoginRequest(CreateDeviceInfo(), deviceId));
        var newTokenId = second!.Device.TokenId!.Value;

        Assert.NotEqual(oldTokenId, newTokenId);
        Assert.True((await AuthService.ValidateAndExtendSessionAsync(deviceId, newTokenId)).IsValid);
        Assert.False((await AuthService.ValidateAndExtendSessionAsync(deviceId, oldTokenId)).IsValid);
        Assert.True((await AuthService.ValidateAndExtendSessionAsync(deviceId, newTokenId)).IsValid);
    }

    [Fact]
    public void SessionCache_ARequestThatReadTheOldTokenBeforeASignIn_IsNeverReturned()
    {
        var deviceId = Guid.NewGuid();
        var oldTokenId = Guid.NewGuid();
        var newTokenId = Guid.NewGuid();

        // a request with the old token reads the device, then a sign-in saves a new token
        var oldVersion = _sessionCache.GetVersion(deviceId);
        _sessionCache.InvalidateSession(deviceId);
        _sessionCache.SetSession(deviceId, oldTokenId, DateTime.UtcNow.AddDays(30), DateTime.UtcNow, oldVersion);

        Assert.Null(_sessionCache.GetSession(deviceId));

        // a request that reads after the sign-in caches the new token
        _sessionCache.SetSession(deviceId, newTokenId, DateTime.UtcNow.AddDays(30), DateTime.UtcNow,
            _sessionCache.GetVersion(deviceId));
        Assert.Equal(newTokenId, _sessionCache.GetSession(deviceId)?.TokenId);

        // the old request writes late, over the new token: a miss, so the next request reads the database
        _sessionCache.SetSession(deviceId, oldTokenId, DateTime.UtcNow.AddDays(30), DateTime.UtcNow, oldVersion);
        Assert.Null(_sessionCache.GetSession(deviceId));
    }

    [Fact]
    public async Task ValidateAndExtendSessionAsync_ValidSession_ReturnsValid()
    {
        // arrange
        var registerResult = await AuthService.RegisterAsync(
            new RegisterRequest("sessionuser", "password123", CreateDeviceInfo()));

        // act
        var result = await AuthService.ValidateAndExtendSessionAsync(
            registerResult!.Device.Id,
            registerResult.Device.TokenId!.Value);

        // assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task ValidateAndExtendSessionAsync_InvalidDeviceId_ReturnsInvalid()
    {
        // arrange
        var nonExistentDeviceId = Guid.NewGuid();
        var tokenId = Guid.NewGuid();

        // act
        var result = await AuthService.ValidateAndExtendSessionAsync(nonExistentDeviceId, tokenId);

        // assert
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task ValidateAndExtendSessionAsync_WrongTokenId_ReturnsInvalid()
    {
        // arrange
        var registerResult = await AuthService.RegisterAsync(
            new RegisterRequest("tokenuser", "password123", CreateDeviceInfo()));

        var wrongTokenId = Guid.NewGuid();

        // act
        var result = await AuthService.ValidateAndExtendSessionAsync(
            registerResult!.Device.Id,
            wrongTokenId);

        // assert
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task ValidateAndExtendSessionAsync_ExpiredSession_ReturnsInvalid()
    {
        // arrange
        var registerResult = await AuthService.RegisterAsync(
            new RegisterRequest("expireduser", "password123", CreateDeviceInfo()));

        // Manually expire the session
        var device = await TestDatabase.Context.Devices.FindAsync(registerResult!.Device.Id);
        device!.SessionExpiresAt = DateTime.UtcNow.AddDays(-1);
        await TestDatabase.Context.SaveChangesAsync();

        // act
        var result = await AuthService.ValidateAndExtendSessionAsync(
            registerResult.Device.Id,
            registerResult.Device.TokenId!.Value);

        // assert
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task ValidateAndExtendSessionAsync_SessionNearExpiry_ExtendsSession()
    {
        // arrange
        var registerResult = await AuthService.RegisterAsync(
            new RegisterRequest("extenduser", "password123", CreateDeviceInfo()));

        // Set session to expire in 3 days (less than 7 day threshold)
        var device = await TestDatabase.Context.Devices.FindAsync(registerResult!.Device.Id);
        var originalExpiry = DateTime.UtcNow.AddDays(3);
        device!.SessionExpiresAt = originalExpiry;
        await TestDatabase.Context.SaveChangesAsync();

        // act
        var result = await AuthService.ValidateAndExtendSessionAsync(
            registerResult.Device.Id,
            registerResult.Device.TokenId!.Value);

        // assert
        Assert.True(result.IsValid);
        Assert.True(result.Extended);

        // Verify session was extended
        await TestDatabase.Context.Entry(device).ReloadAsync();
        Assert.True(device.SessionExpiresAt > originalExpiry);
    }

    [Fact]
    public async Task ValidateAndExtendSessionAsync_SessionNotNearExpiry_DoesNotExtend()
    {
        // arrange
        var registerResult = await AuthService.RegisterAsync(
            new RegisterRequest("noextenduser", "password123", CreateDeviceInfo()));

        // Session is set to 30 days by default, which is more than 7 days
        // act
        var result = await AuthService.ValidateAndExtendSessionAsync(
            registerResult!.Device.Id,
            registerResult.Device.TokenId!.Value);

        // assert
        Assert.True(result.IsValid);
        Assert.False(result.Extended);
    }

    [Fact]
    public async Task LogoutAsync_ValidDevice_ClearsSession()
    {
        // arrange
        var registerResult = await AuthService.RegisterAsync(
            new RegisterRequest("logoutuser", "password123", CreateDeviceInfo()));

        // act
        var ended = await AuthService.LogoutAsync(registerResult!.Device.Id, registerResult.Device.TokenId!.Value);

        // assert
        Assert.True(ended);
        var device = await TestDatabase.Context.Devices.AsNoTracking().SingleAsync(d => d.Id == registerResult.Device.Id);
        Assert.Null(device.TokenId);
        Assert.Null(device.SessionExpiresAt);
    }

    [Fact]
    public async Task LogoutAsync_NonExistentDevice_DoesNotThrow()
    {
        // arrange
        var nonExistentDeviceId = Guid.NewGuid();

        // act & assert - should not throw
        Assert.False(await AuthService.LogoutAsync(nonExistentDeviceId, Guid.NewGuid()));
    }

    [Fact]
    public async Task LogoutAsync_AfterANewSignInOnTheDevice_KeepsTheNewSession()
    {
        await UserService.CreateUserAsync("againuser", "password123");
        var old = await AuthService.LoginAsync(new LoginRequest("againuser", "password123", CreateDeviceInfo()));
        var oldToken = old!.Device.TokenId!.Value;
        var again = await AuthService.LoginAsync(new LoginRequest("againuser", "password123", CreateDeviceInfo(), old.Device.Id));
        var newToken = again!.Device.TokenId!.Value;
        Assert.Equal(old.Device.Id, again.Device.Id);

        // The first session's sign-out was slow and runs now.
        Assert.False(await AuthService.LogoutAsync(old.Device.Id, oldToken));

        Assert.True((await AuthService.ValidateAndExtendSessionAsync(again.Device.Id, newToken)).IsValid);
    }

    [Fact]
    public async Task GenerateToken_ValidUserAndDevice_ReturnsValidJwt()
    {
        // arrange
        var user = await UserService.CreateUserAsync("jwtuser", "password123");
        var device = new Device
        {
            UserId = user.Id,
            Name = "Test Device",
            Type = DeviceType.Web,
            OS = OS.Windows,
            TokenId = Guid.NewGuid(),
            SessionExpiresAt = DateTime.UtcNow.AddDays(30),
            LastSeenAt = DateTime.UtcNow
        };
        TestDatabase.Context.Devices.Add(device);
        await TestDatabase.Context.SaveChangesAsync();

        // act
        var token = AuthService.GenerateToken(user, device);

        // assert
        Assert.NotEmpty(token);

        // Verify token can be decoded
        var handler = new JwtSecurityTokenHandler();
        var jwtToken = handler.ReadJwtToken(token);

        Assert.Equal(user.Id.ToString(), jwtToken.Subject);
        Assert.Equal(user.Username, jwtToken.Claims.First(c => c.Type == JwtRegisteredClaimNames.Name).Value);
        Assert.Equal(device.TokenId.ToString(), jwtToken.Id);
        Assert.Equal(device.Id.ToString(), jwtToken.Claims.First(c => c.Type == AuthConstants.ClaimTypes.DeviceId).Value);
        Assert.Equal(user.Role.ToString(), jwtToken.Claims.First(c => c.Type == AuthConstants.ClaimTypes.Role).Value);
    }

    [Fact]
    public async Task GenerateToken_ExpiresAfterOneHour()
    {
        // arrange
        await UserService.CreateUserAsync("lifetimeuser", "password123");
        var login = await AuthService.LoginAsync(new LoginRequest("lifetimeuser", "password123", NativeDevice()));

        // act
        var jwtToken = new JwtSecurityTokenHandler().ReadJwtToken(login!.Token);

        // assert
        Assert.InRange(jwtToken.ValidTo, DateTime.UtcNow.AddMinutes(59), DateTime.UtcNow.AddMinutes(61));
    }

    private static DeviceInfo NativeDevice() => new("Phone", DeviceType.Native, OS.iOS);

    [Fact]
    public async Task LoginAsync_NativeDevice_GetsRefreshToken_WebDeviceDoesNot()
    {
        await UserService.CreateUserAsync("refreshuser", "password123");

        var native = await AuthService.LoginAsync(new LoginRequest("refreshuser", "password123", NativeDevice()));
        var web = await AuthService.LoginAsync(new LoginRequest("refreshuser", "password123", CreateDeviceInfo()));

        Assert.NotNull(native!.RefreshToken);
        Assert.StartsWith(native.Device.Id + ".", native.RefreshToken);
        Assert.Null(web!.RefreshToken);
    }

    [Fact]
    public async Task RefreshAsync_SameTokenWorksRepeatedly_EvenAfterTheSessionWouldHaveLapsed()
    {
        await UserService.CreateUserAsync("foreveruser", "password123");
        var login = await AuthService.LoginAsync(new LoginRequest("foreveruser", "password123", NativeDevice()));
        var refreshToken = login!.RefreshToken!;

        // weeks unopened: the sliding session has run out
        var device = await TestDatabase.Context.Devices.FindAsync(login.Device.Id);
        device!.SessionExpiresAt = DateTime.UtcNow.AddDays(-10);
        await TestDatabase.Context.SaveChangesAsync();

        var first = await AuthService.RefreshAsync(refreshToken);
        var second = await AuthService.RefreshAsync(refreshToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(refreshToken, second.RefreshToken);
        Assert.True(device.SessionExpiresAt > DateTime.UtcNow.AddDays(29));
        var validation = await AuthService.ValidateAndExtendSessionAsync(device.Id, device.TokenId!.Value);
        Assert.True(validation.IsValid);
    }

    [Fact]
    public async Task RefreshAsync_WrongSecret_IsRejected_ButDoesNotEndTheSession()
    {
        await UserService.CreateUserAsync("guessuser", "password123");
        var login = await AuthService.LoginAsync(new LoginRequest("guessuser", "password123", NativeDevice()));

        var guessed = await AuthService.RefreshAsync($"{login!.Device.Id}.not-the-secret");
        var real = await AuthService.RefreshAsync(login.RefreshToken!);

        Assert.Null(guessed);
        Assert.NotNull(real);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("not-a-guid.secret")]
    public async Task RefreshAsync_MalformedToken_ReturnsNull(string token)
    {
        Assert.Null(await AuthService.RefreshAsync(token));
    }

    [Fact]
    public async Task RefreshAsync_AfterLogout_ReturnsNull()
    {
        await UserService.CreateUserAsync("logoutuser", "password123");
        var login = await AuthService.LoginAsync(new LoginRequest("logoutuser", "password123", NativeDevice()));

        await AuthService.LogoutAsync(login!.Device.Id, login.Device.TokenId!.Value);
        // As the next request: its own context, with nothing tracked
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Null(await AuthService.RefreshAsync(login.RefreshToken!));
    }

    [Fact]
    public async Task RefreshAsync_AfterDeviceRemoved_ReturnsNull()
    {
        await UserService.CreateUserAsync("removeduser", "password123");
        var login = await AuthService.LoginAsync(new LoginRequest("removeduser", "password123", NativeDevice()));
        var deviceService = new DeviceService(TestDatabase.Context, _sessionCache);

        await deviceService.DeleteDeviceAsync(login!.User.Id, login.Device.Id);

        Assert.Null(await AuthService.RefreshAsync(login.RefreshToken!));
    }

    [Fact]
    public async Task GenerateToken_HasExpectedClaims()
    {
        // arrange
        var user = await UserService.CreateUserAsync("claimsuser", "password123");
        var device = new Device
        {
            UserId = user.Id,
            Name = "Test Device",
            Type = DeviceType.Web,
            OS = OS.Windows,
            TokenId = Guid.NewGuid(),
            SessionExpiresAt = DateTime.UtcNow.AddDays(30),
            LastSeenAt = DateTime.UtcNow
        };
        TestDatabase.Context.Devices.Add(device);
        await TestDatabase.Context.SaveChangesAsync();

        // act
        var token = AuthService.GenerateToken(user, device);

        // assert
        var handler = new JwtSecurityTokenHandler();
        var jwtToken = handler.ReadJwtToken(token);

        // Verify all expected claims are present
        var claims = jwtToken.Claims.ToList();
        Assert.Contains(claims, c => c.Type == JwtRegisteredClaimNames.Sub && c.Value == user.Id.ToString());
        Assert.Contains(claims, c => c.Type == JwtRegisteredClaimNames.Name && c.Value == user.Username);
        Assert.Contains(claims, c => c.Type == JwtRegisteredClaimNames.Jti && c.Value == device.TokenId.ToString());
        Assert.Contains(claims, c => c.Type == AuthConstants.ClaimTypes.DeviceId && c.Value == device.Id.ToString());
        Assert.Contains(claims, c => c.Type == AuthConstants.ClaimTypes.Role && c.Value == user.Role.ToString());
    }

    // Signing in without a password (local network)

    [Fact]
    public async Task LocalLogin_SignsInAsTheOldestAdmin_WithATokenAndDevice()
    {
        var owner = await UserService.CreateUserAsync("owner", "password123");       // first user: admin
        var laterAdmin = await UserService.CreateUserAsync("second-admin", "password123", UserRole.Admin);
        await UserService.CreateUserAsync("listener", "password123");
        // Created in the same second in a test: make the order explicit
        owner.CreatedAt = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        laterAdmin.CreatedAt = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await TestDatabase.Context.SaveChangesAsync();

        var result = await AuthService.LocalLoginAsync(new LocalLoginRequest(CreateDeviceInfo("Desktop")));

        Assert.NotNull(result);
        Assert.Equal(owner.Id, result.User.Id);
        Assert.False(string.IsNullOrEmpty(result.Token));
        Assert.Equal("Desktop", result.Device.Name);
    }

    [Fact]
    public async Task LocalLogin_BeforeSetup_IsNull()
    {
        Assert.Null(await AuthService.LocalLoginAsync(new LocalLoginRequest(CreateDeviceInfo())));
    }
}
