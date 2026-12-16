using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

public record CachedSession(
    Guid DeviceId,
    Guid TokenId,
    DateTime SessionExpiresAt,
    DateTime LastSeenAt,
    DateTime CachedAt
);

public interface ISessionCacheService
{
    CachedSession? GetSession(Guid deviceId);
    /// <summary>Changes each time the device's session is invalidated. Read it before reading the device.</summary>
    long GetVersion(Guid deviceId);
    /// <summary>Caches the session, unless it was invalidated after <paramref name="version"/> was read.</summary>
    void SetSession(Guid deviceId, Guid tokenId, DateTime sessionExpiresAt, DateTime lastSeenAt, long version);
    void InvalidateSession(Guid deviceId);
    bool ShouldUpdateLastSeen(CachedSession session);
}

public class SessionCacheService : ISessionCacheService
{
    private readonly IMemoryCache _cache;
    private readonly ILogger<SessionCacheService> _logger;
    private readonly ConcurrentDictionary<Guid, long> _versions = new();
    private readonly Lock _lock = new();

    // Cache entries for 2 minutes - short enough to catch invalidations reasonably quickly
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(2);

    // Only update LastSeenAt in the database if the cached value is older than 5 minutes
    private static readonly TimeSpan LastSeenUpdateThreshold = TimeSpan.FromMinutes(5);

    public SessionCacheService(IMemoryCache cache, ILogger<SessionCacheService> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    private static string GetCacheKey(Guid deviceId) => $"session:{deviceId}";

    public CachedSession? GetSession(Guid deviceId)
    {
        var cacheKey = GetCacheKey(deviceId);
        if (_cache.TryGetValue(cacheKey, out CachedSession? session))
        {
            _logger.LogDebug("Session cache hit for device {DeviceId}", deviceId);
            return session;
        }

        _logger.LogDebug("Session cache miss for device {DeviceId}", deviceId);
        return null;
    }

    public long GetVersion(Guid deviceId) => _versions.GetValueOrDefault(deviceId);

    public void SetSession(Guid deviceId, Guid tokenId, DateTime sessionExpiresAt, DateTime lastSeenAt, long version)
    {
        var cacheKey = GetCacheKey(deviceId);
        var session = new CachedSession(deviceId, tokenId, sessionExpiresAt, lastSeenAt, DateTime.UtcNow);

        var options = new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(CacheDuration)
            .SetSize(1); // Each session entry counts as 1 unit towards the cache size limit

        lock (_lock)
        {
            // A sign-in, refresh or sign-out invalidated the session after this device was read:
            // the session read may hold an old token, so it must not go back into the cache.
            if (GetVersion(deviceId) != version)
            {
                _logger.LogDebug("Session for device {DeviceId} changed while it was read, not cached", deviceId);
                return;
            }

            _cache.Set(cacheKey, session, options);
        }
        _logger.LogDebug("Session cached for device {DeviceId}, expires at {ExpiresAt}", deviceId, sessionExpiresAt);
    }

    public void InvalidateSession(Guid deviceId)
    {
        var cacheKey = GetCacheKey(deviceId);
        lock (_lock)
        {
            _versions.AddOrUpdate(deviceId, 1, (_, v) => v + 1);
            _cache.Remove(cacheKey);
        }
        _logger.LogDebug("Session cache invalidated for device {DeviceId}", deviceId);
    }

    public bool ShouldUpdateLastSeen(CachedSession session)
    {
        // Only update LastSeenAt if it's been more than the threshold since the last update
        return DateTime.UtcNow - session.LastSeenAt > LastSeenUpdateThreshold;
    }
}
