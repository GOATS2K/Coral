using Coral.Services.Indexer;

namespace Coral.Api.Workers;

/// <summary>Runs the artwork repair once at startup. Does nothing once no artwork points into a music folder.</summary>
public class ArtworkRepairWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ArtworkRepairWorker> _logger;

    public ArtworkRepairWorker(IServiceScopeFactory scopeFactory, ILogger<ArtworkRepairWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var repair = scope.ServiceProvider.GetRequiredService<IArtworkRepair>();
            var repaired = await repair.Run(stoppingToken);
            if (repaired > 0)
            {
                _logger.LogInformation("Picked the artwork of {Count} albums again", repaired);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Artwork repair failed");
        }
    }
}
