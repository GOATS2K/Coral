using System.Text.Json;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Integrations;

public interface IIntegrationService
{
    Task<List<UserIntegration>> GetUserIntegrationsAsync(Guid userId);
    Task<UserIntegration?> GetIntegrationAsync(Guid userId, string integrationName);
    Task<T?> GetIntegrationConfigAsync<T>(Guid userId, string integrationName) where T : class;
    Task SaveIntegrationAsync<T>(Guid userId, string integrationName, T config) where T : class;
    Task<bool> DeleteIntegrationAsync(Guid userId, string integrationName);
}

public class IntegrationService : IIntegrationService
{
    private readonly CoralDbContext _context;

    public IntegrationService(CoralDbContext context)
    {
        _context = context;
    }

    public async Task<List<UserIntegration>> GetUserIntegrationsAsync(Guid userId)
    {
        return await _context.UserIntegrations
            .Where(ui => ui.UserId == userId)
            .ToListAsync();
    }

    public async Task<UserIntegration?> GetIntegrationAsync(Guid userId, string integrationName)
    {
        return await _context.UserIntegrations
            .FirstOrDefaultAsync(ui => ui.UserId == userId && ui.IntegrationName == integrationName);
    }

    public async Task<T?> GetIntegrationConfigAsync<T>(Guid userId, string integrationName) where T : class
    {
        var integration = await GetIntegrationAsync(userId, integrationName);
        if (integration == null)
        {
            return null;
        }

        return JsonSerializer.Deserialize<T>(integration.Config);
    }

    public async Task SaveIntegrationAsync<T>(Guid userId, string integrationName, T config) where T : class
    {
        var integration = await GetIntegrationAsync(userId, integrationName);
        var configJson = JsonSerializer.Serialize(config);
        var configType = typeof(T).FullName ?? typeof(T).Name;

        if (integration == null)
        {
            integration = new UserIntegration
            {
                UserId = userId,
                IntegrationName = integrationName,
                Config = configJson,
                ConfigType = configType
            };
            _context.UserIntegrations.Add(integration);
        }
        else
        {
            integration.Config = configJson;
            integration.ConfigType = configType;
            integration.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
    }

    public async Task<bool> DeleteIntegrationAsync(Guid userId, string integrationName)
    {
        var integration = await GetIntegrationAsync(userId, integrationName);
        if (integration == null)
        {
            return false;
        }

        _context.UserIntegrations.Remove(integration);
        await _context.SaveChangesAsync();
        return true;
    }
}
