using System.Text;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Coral.Services;

public interface IAuthService
{
    Task<AuthResult?> LoginAsync(LoginRequest request);
    Task<AuthResult?> RegisterAsync(RegisterRequest request);

    /// <summary>Signs in as the server's owner (the first admin) without a password. Null when there's no admin yet.</summary>
    Task<AuthResult?> LocalLoginAsync(LocalLoginRequest request);

    /// <summary>
    /// For Coral Desktop's built-in server only (never an endpoint): signs in as the owner, and first makes the owner,
    /// with no password and the name `ownerName`, when the server has no users yet.
    /// </summary>
    Task<AuthResult> OwnerLoginAsync(LocalLoginRequest request, string ownerName);
    Task<SessionValidationResult> ValidateAndExtendSessionAsync(Guid deviceId, Guid tokenId);
    /// <summary>
    /// Ends the device's session that <paramref name="tokenId"/> belongs to. False when the device has no such session:
    /// a sign-in that came after a slow sign-out keeps its session.
    /// </summary>
    Task<bool> LogoutAsync(Guid deviceId, Guid tokenId);
    string GenerateToken(User user, Device device);

    /// <summary>
    /// Trades a native session's refresh token for a new access token, and renews the session.
    /// Null when the token doesn't belong to a session that is still signed in.
    /// </summary>
    Task<RefreshResponse?> RefreshAsync(string refreshToken);
}

public class AuthService : IAuthService
{
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromHours(1);

    private readonly CoralDbContext _context;
    private readonly IUserService _userService;
    private readonly JwtSettings _jwtSettings;
    private readonly ISessionCacheService _sessionCache;

    public AuthService(
        CoralDbContext context,
        IUserService userService,
        IOptions<ServerConfiguration> config,
        ISessionCacheService sessionCache)
    {
        _context = context;
        _userService = userService;
        _jwtSettings = config.Value.Jwt;
        _sessionCache = sessionCache;
    }

    public async Task<AuthResult?> LoginAsync(LoginRequest request)
    {
        var user = await _userService.GetUserByUsernameAsync(request.Username);
        if (user == null)
            return null;

        var result = _userService.ValidatePassword(user, request.Password);
        if (result == PasswordVerificationResult.Failed)
            return null;

        var device = await GetOrCreateDeviceAsync(user.Id, request.Device, request.DeviceId);
        var token = GenerateToken(user, device);

        return new AuthResult(user, device, token, await IssueRefreshTokenIfNative(device));
    }

    public async Task<AuthResult?> LocalLoginAsync(LocalLoginRequest request)
    {
        var owner = await FindOwnerAsync();
        if (owner == null)
            return null;

        return await SignInAsync(owner, request);
    }

    public async Task<AuthResult> OwnerLoginAsync(LocalLoginRequest request, string ownerName)
    {
        var owner = await FindOwnerAsync();
        if (owner == null && !await _context.Users.AnyAsync())
            owner = await _userService.CreateOwnerWithoutPasswordAsync(ownerName);
        // Null: another call made the owner at the same time
        owner ??= await FindOwnerAsync()
                  ?? throw new InvalidOperationException("This server has users but no admin.");

        return await SignInAsync(owner, request);
    }

    /// <summary>The server's owner: its first admin.</summary>
    private Task<User?> FindOwnerAsync() =>
        _context.Users
            .Where(u => u.Role == UserRole.Admin)
            .OrderBy(u => u.CreatedAt)
            .FirstOrDefaultAsync();

    private async Task<AuthResult> SignInAsync(User owner, LocalLoginRequest request)
    {
        var device = await GetOrCreateDeviceAsync(owner.Id, request.Device, request.DeviceId);
        var token = GenerateToken(owner, device);

        return new AuthResult(owner, device, token, await IssueRefreshTokenIfNative(device));
    }

    public async Task<AuthResult?> RegisterAsync(RegisterRequest request)
    {
        // Check if username already exists
        var existingUser = await _userService.GetUserByUsernameAsync(request.Username);
        if (existingUser != null)
            return null;

        var user = await _userService.CreateUserAsync(request.Username, request.Password);
        var device = await GetOrCreateDeviceAsync(user.Id, request.Device, null);
        var token = GenerateToken(user, device);

        return new AuthResult(user, device, token, await IssueRefreshTokenIfNative(device));
    }

    public async Task<RefreshResponse?> RefreshAsync(string refreshToken)
    {
        var separator = refreshToken.IndexOf('.');
        if (separator < 0 || !Guid.TryParse(refreshToken[..separator], out var deviceId))
            return null;

        var device = await _context.Devices
            .Include(d => d.User)
            .FirstOrDefaultAsync(d => d.Id == deviceId);
        if (device?.RefreshTokenHash == null || device.TokenId == null)
            return null;

        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(device.RefreshTokenHash),
                Convert.FromHexString(HashRefreshToken(refreshToken))))
            return null;

        // no expiry: the session lasts however long the app goes unopened, until it is signed out
        device.SessionExpiresAt = DateTime.UtcNow.AddDays(_jwtSettings.SessionExpirationDays);
        device.LastSeenAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        _sessionCache.InvalidateSession(device.Id);

        return new RefreshResponse(GenerateToken(device.User, device), refreshToken);
    }

    private async Task<string?> IssueRefreshTokenIfNative(Device device)
    {
        if (device.Type != DeviceType.Native)
            return null;

        // "{deviceId}.{256 random bits}", stored hashed
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var refreshToken = $"{device.Id}.{secret}";
        device.RefreshTokenHash = HashRefreshToken(refreshToken);
        await _context.SaveChangesAsync();
        return refreshToken;
    }

    private static string HashRefreshToken(string refreshToken)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
    }

    public async Task<SessionValidationResult> ValidateAndExtendSessionAsync(Guid deviceId, Guid tokenId)
    {
        // Check cache first
        var cachedSession = _sessionCache.GetSession(deviceId);
        if (cachedSession != null)
            return await ValidateFromCache(cachedSession, deviceId, tokenId);

        return await ValidateFromDatabase(deviceId, tokenId);
    }

    private async Task<SessionValidationResult> ValidateFromCache(CachedSession cachedSession, Guid deviceId, Guid tokenId)
    {
        // Cached session is invalid - tokenId mismatch or expired
        if (cachedSession.TokenId != tokenId || cachedSession.SessionExpiresAt < DateTime.UtcNow)
        {
            _sessionCache.InvalidateSession(deviceId);
            return new SessionValidationResult(false, false);
        }

        var daysRemaining = (cachedSession.SessionExpiresAt - DateTime.UtcNow).TotalDays;
        var needsExtension = daysRemaining < 7;
        var needsLastSeenUpdate = _sessionCache.ShouldUpdateLastSeen(cachedSession);

        // No DB update needed - return immediately
        if (!needsLastSeenUpdate && !needsExtension)
            return new SessionValidationResult(true, false);

        // Needs DB update - fall through to database validation
        return await ValidateFromDatabase(deviceId, tokenId);
    }

    private async Task<SessionValidationResult> ValidateFromDatabase(Guid deviceId, Guid tokenId)
    {
        // Read before the device: a sign-in that saves a new token after this read raises it,
        // so the cache never returns the old token this request may cache.
        var cacheVersion = _sessionCache.GetVersion(deviceId);
        var device = await _context.Devices.FindAsync(deviceId);
        if (device == null || device.TokenId != tokenId || device.SessionExpiresAt == null || device.SessionExpiresAt < DateTime.UtcNow)
        {
            _sessionCache.InvalidateSession(deviceId);
            return new SessionValidationResult(false, false);
        }

        device.LastSeenAt = DateTime.UtcNow;

        var daysRemaining = (device.SessionExpiresAt.Value - DateTime.UtcNow).TotalDays;
        var extended = daysRemaining < 7;
        if (extended)
            device.SessionExpiresAt = DateTime.UtcNow.AddDays(_jwtSettings.SessionExpirationDays);

        await _context.SaveChangesAsync();

        _sessionCache.SetSession(deviceId, device.TokenId.Value, device.SessionExpiresAt.Value, device.LastSeenAt, cacheVersion);

        return new SessionValidationResult(true, extended);
    }

    public async Task<bool> LogoutAsync(Guid deviceId, Guid tokenId)
    {
        // One statement, so a sign-in at the same moment is either before it or after it
        var ended = await _context.Devices
            .Where(d => d.Id == deviceId && d.TokenId == tokenId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(d => d.TokenId, (Guid?)null)
                .SetProperty(d => d.SessionExpiresAt, (DateTime?)null)
                .SetProperty(d => d.RefreshTokenHash, (string?)null));
        _sessionCache.InvalidateSession(deviceId);
        return ended > 0;
    }

    public string GenerateToken(User user, Device device)
    {
        var tokenHandler = new JwtSecurityTokenHandler();
        var key = Convert.FromBase64String(_jwtSettings.Secret);

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Name, user.Username),
                new Claim(JwtRegisteredClaimNames.Jti, device.TokenId!.Value.ToString()),
                new Claim(AuthConstants.ClaimTypes.Role, user.Role.ToString()),
                new Claim(AuthConstants.ClaimTypes.DeviceId, device.Id.ToString())
            ]),
            // Short-lived: native clients renew it at POST /api/auth/refresh. The database session
            // (TokenId, SessionExpiresAt) is checked on every request as well.
            Expires = DateTime.UtcNow.Add(AccessTokenLifetime),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(key),
                SecurityAlgorithms.HmacSha256Signature
            )
        };

        var token = tokenHandler.CreateToken(tokenDescriptor);
        return tokenHandler.WriteToken(token);
    }

    private async Task<Device> GetOrCreateDeviceAsync(Guid userId, DeviceInfo info, Guid? existingDeviceId)
    {
        Device? device = null;

        if (existingDeviceId.HasValue)
        {
            device = await _context.Devices
                .FirstOrDefaultAsync(d => d.Id == existingDeviceId.Value && d.UserId == userId);
        }

        if (device == null)
        {
            device = new Device
            {
                UserId = userId,
                Name = info.Name,
                Type = info.Type,
                OS = info.OS
            };
            _context.Devices.Add(device);
        }
        else
        {
            // Update device info in case it changed
            device.Name = info.Name;
            device.Type = info.Type;
            device.OS = info.OS;
        }

        // Create new session
        device.TokenId = Guid.NewGuid();
        device.SessionExpiresAt = DateTime.UtcNow.AddDays(_jwtSettings.SessionExpirationDays);
        device.LastSeenAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        // The device may have a cached session with its old token
        _sessionCache.InvalidateSession(device.Id);
        return device;
    }
}
