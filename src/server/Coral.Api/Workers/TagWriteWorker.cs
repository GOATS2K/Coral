using Coral.Services.DataMigrations;
using Coral.Services.RemoteControl;
using Coral.Services.Tagging;

namespace Coral.Api.Workers;

/// <summary>
/// Runs the tag editor's changes to music files one at a time (<see cref="TagWriteQueue"/>). A file that waits
/// (it was playing or in use) is written as soon as no device has it open; a check every 5 minutes, and one at start,
/// writes the files another app held open, which Coral can't be told about.
/// </summary>
public class TagWriteWorker(
    TagWriteQueue queue,
    TagWriter writer,
    PlayingTracks playing,
    DataMigrationStatus migrations,
    TagStartup startup,
    IServiceScopeFactory scopes,
    ILogger<TagWriteWorker> logger) : BackgroundService
{
    public static TimeSpan FallbackInterval { get; set; } = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Copies a power cut left behind go before anything else touches a file; a rename cut off is finished before
        // any scan (they wait for startup)
        try
        {
            writer.CleanUpLeftovers();
            await migrations.Completed.WaitAsync(stoppingToken);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TagEditService>().Recover(stoppingToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Coral could not finish the tag editor's work from before the start");
        }
        finally
        {
            startup.Done();
        }

        playing.Freed += OnFreed;
        var fallback = Fallback(stoppingToken);
        WriteWaiting(null);
        try
        {
            await foreach (var work in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await work(stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogError(e, "A tag editor change failed");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down: a write in progress leaves the file as it was
        }
        finally
        {
            playing.Freed -= OnFreed;
            await fallback;
        }
    }

    private void OnFreed(IReadOnlyCollection<Guid> trackIds) => WriteWaiting(trackIds.ToList());

    private void WriteWaiting(IReadOnlyCollection<Guid>? trackIds) => queue.Post(async cancellationToken =>
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TagEditService>().WriteWaiting(trackIds, cancellationToken);
    });

    private async Task Fallback(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FallbackInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                WriteWaiting(null);
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }
}
