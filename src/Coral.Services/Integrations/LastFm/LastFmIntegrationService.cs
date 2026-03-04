using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RestSharp;

namespace Coral.Services.Integrations.LastFm;

public interface ILastFmIntegrationService
{
    Task SaveConfigAsync(Guid userId, LastFmUserConfig config);
    Task<LastFmUserConfig?> GetConfigAsync(Guid userId);
    Task<bool> DeleteConfigAsync(Guid userId);
    Task<bool> DisconnectSessionAsync(Guid userId);
    string CreateCallbackToken(Guid userId);
    Guid? ValidateCallbackToken(string token);
    string GetAuthorizationUrl(LastFmUserConfig config, string callbackUrl);
    Task<LastFmSessionResult?> ExchangeTokenForSessionAsync(LastFmUserConfig config, string token);
}

public class LastFmIntegrationService : ILastFmIntegrationService
{
    public const string IntegrationName = "LastFm";

    private readonly IIntegrationService _integrationService;
    private readonly ILogger<LastFmIntegrationService> _logger;
    private readonly RestClient _client;

    // In-memory callback token storage with expiration
    private static readonly ConcurrentDictionary<string, (Guid UserId, DateTime ExpiresAt)> _callbackTokens = new();

    public LastFmIntegrationService(
        IIntegrationService integrationService,
        ILogger<LastFmIntegrationService> logger)
    {
        _integrationService = integrationService;
        _logger = logger;
        _client = new RestClient("https://ws.audioscrobbler.com/2.0/");
    }

    public async Task SaveConfigAsync(Guid userId, LastFmUserConfig config)
    {
        await _integrationService.SaveIntegrationAsync(userId, IntegrationName, config);
    }

    public async Task<LastFmUserConfig?> GetConfigAsync(Guid userId)
    {
        return await _integrationService.GetIntegrationConfigAsync<LastFmUserConfig>(userId, IntegrationName);
    }

    public async Task<bool> DeleteConfigAsync(Guid userId)
    {
        return await _integrationService.DeleteIntegrationAsync(userId, IntegrationName);
    }

    public async Task<bool> DisconnectSessionAsync(Guid userId)
    {
        var config = await GetConfigAsync(userId);
        if (config == null)
        {
            return false;
        }

        config.SessionKey = null;
        config.Username = null;
        await SaveConfigAsync(userId, config);
        return true;
    }

    public string CreateCallbackToken(Guid userId)
    {
        // Clean up expired tokens
        CleanupExpiredTokens();

        // Generate a random token
        var tokenBytes = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(tokenBytes);
        var token = Convert.ToBase64String(tokenBytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');

        // Store with 5-minute expiration
        var expiresAt = DateTime.UtcNow.AddMinutes(5);
        _callbackTokens[token] = (userId, expiresAt);

        return token;
    }

    public Guid? ValidateCallbackToken(string token)
    {
        if (!_callbackTokens.TryRemove(token, out var entry))
        {
            return null;
        }

        if (DateTime.UtcNow > entry.ExpiresAt)
        {
            return null;
        }

        return entry.UserId;
    }

    private static void CleanupExpiredTokens()
    {
        var now = DateTime.UtcNow;
        var expiredTokens = _callbackTokens
            .Where(kvp => now > kvp.Value.ExpiresAt)
            .Select(kvp => kvp.Key)
            .ToList();

        foreach (var token in expiredTokens)
        {
            _callbackTokens.TryRemove(token, out _);
        }
    }

    public string GetAuthorizationUrl(LastFmUserConfig config, string callbackUrl)
    {
        return $"https://www.last.fm/api/auth?api_key={config.ApiKey}&cb={Uri.EscapeDataString(callbackUrl)}";
    }

    public async Task<LastFmSessionResult?> ExchangeTokenForSessionAsync(LastFmUserConfig config, string token)
    {
        var request = new RestRequest()
            .AddParameter("api_key", config.ApiKey)
            .AddParameter("method", "auth.getSession")
            .AddParameter("token", token);

        var signature = GenerateRequestSignature(request, config.SharedSecret);
        request.AddParameter("api_sig", signature);
        request.AddParameter("format", "json");

        try
        {
            var response = await _client.GetAsync<GetSessionResponse>(request);
            if (response?.Session == null)
            {
                _logger.LogError("Failed to get session from Last.fm - response was null or missing session");
                return null;
            }

            _logger.LogInformation("Successfully authenticated with Last.fm as {Username}", response.Session.Name);
            return new LastFmSessionResult(response.Session.Key, response.Session.Name);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to exchange token for session");
            return null;
        }
    }

    private static string GenerateRequestSignature(RestRequest request, string sharedSecret)
    {
        var queryParams = request.Parameters
            .Where(a => a.Type == ParameterType.GetOrPost)
            .OrderBy(o => o.Name)
            .ToList();

        var queryString = string.Join("", queryParams.Select(q => $"{q.Name}{q.Value}")) + sharedSecret;
        var checksumBytes = MD5.HashData(Encoding.UTF8.GetBytes(queryString));
        return Convert.ToHexString(checksumBytes);
    }

    // Response types for Last.fm API
    private class GetSessionResponse
    {
        [JsonPropertyName("session")]
        public SessionInfo Session { get; set; } = null!;
    }

    private class SessionInfo
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = null!;

        [JsonPropertyName("key")]
        public string Key { get; set; } = null!;

        [JsonPropertyName("subscriber")]
        public int Subscriber { get; set; }
    }
}
