using Coral.Services.Sharing;

namespace Coral.Api.Workers;

/// <summary>
/// Makes the AAC of shared lossless albums in advance, when a link, its downloads or a file changed, and at the start. It
/// also looks after a while by itself: a link ends, and the time for Undo runs out, with no change to tell of it.
/// </summary>
public class SharedAudioWorker(IServiceScopeFactory scopes, SharedAudioSignal signal, ILogger<SharedAudioWorker> logger) : BackgroundService
{
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using (var scope = scopes.CreateAsyncScope())
                {
                    await scope.ServiceProvider.GetRequiredService<SharedAudio>().Prepare(_failed,
                        (e, file) => logger.LogWarning(e, "Couldn't make or delete the shared album file {File}", file), stoppingToken);
                }
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                wait.CancelAfter(SharedAudio.UndoTime);
                await signal.Next(wait.Token);
            }
            catch (OperationCanceledException)
            {
                // Coral stops, or the wait is over
            }
            catch (Exception e)
            {
                logger.LogError(e, "Couldn't prepare the audio of shared albums");
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }
}
