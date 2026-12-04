using Coral.Database;
using Coral.Services.Indexer;

namespace Coral.Api.Workers;

/// <summary>
/// Startup backfills for libraries indexed by older versions: the artist order (does nothing once every track's
/// artist tag has been read), split genre tags (does nothing once every track's genre is split), then album types
/// (writes only albums whose type is out of date).
/// </summary>
public class ArtistOrderBackfillWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ArtistOrderBackfillWorker> _logger;

    public ArtistOrderBackfillWorker(IServiceScopeFactory scopeFactory, ILogger<ArtistOrderBackfillWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var backfill = scope.ServiceProvider.GetRequiredService<IArtistOrderBackfill>();
            var read = await backfill.Run(stoppingToken);
            if (read > 0)
            {
                _logger.LogInformation("Read the artist order of {Count} tracks", read);
            }

            await scope.ServiceProvider.GetRequiredService<IGenreSplitBackfill>().Run(stoppingToken);

            var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
            var retyped = await AlbumTypes.Refresh(context, stoppingToken);
            if (retyped > 0)
            {
                _logger.LogInformation("Updated the type of {Count} albums", retyped);
            }

            var reordered = await AlbumTrackOrder.Refresh(context, stoppingToken);
            if (reordered > 0)
            {
                _logger.LogInformation("Updated the album position of {Count} tracks", reordered);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Artist order backfill failed");
        }
    }
}
