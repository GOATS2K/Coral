using Coral.Services.Indexer;

namespace Coral.Api.Workers;

/// <summary>Runs the audio format backfill once at startup. Does nothing once every file has a codec.</summary>
public class AudioFormatBackfillWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AudioFormatBackfillWorker> _logger;

    public AudioFormatBackfillWorker(IServiceScopeFactory scopeFactory, ILogger<AudioFormatBackfillWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var backfill = scope.ServiceProvider.GetRequiredService<IAudioFormatBackfill>();
            var filled = await backfill.Run(stoppingToken);
            if (filled > 0)
            {
                _logger.LogInformation("Read the audio format of {Count} files", filled);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Audio format backfill failed");
        }
    }
}
