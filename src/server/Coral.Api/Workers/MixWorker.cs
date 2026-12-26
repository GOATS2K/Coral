using System.Diagnostics;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Mixes;

namespace Coral.Api.Workers;

/// <summary>
/// Finds the tunes of the mixes that wait, one mix at a time. The queue is the mixes' state in the database, so it goes on
/// after a restart. While the library isn't known yet, it asks <see cref="FingerprintWorker"/> for the rest and waits.
/// </summary>
public class MixWorker(
    IMixIdentifier identifier,
    LibraryLearning learning,
    MixQueue queue,
    IMixEvents events,
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    ILogger<MixWorker> logger) : BackgroundService
{
    /// <summary>How often it looks whether the library is known by now, while a mix waits for that.</summary>
    public static readonly TimeSpan LearningCheck = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>The fingerprints, kept only while mixes wait: about 250 MB for 28,000 tracks.</summary>
    private FingerprintIndex? _index;

    /// <summary>Mixes whose wait for the library is in the log.</summary>
    private readonly HashSet<Guid> _told = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await With(s => s.RecoverAsync(stoppingToken));
            while (!stoppingToken.IsCancellationRequested)
            {
                TimeSpan? next;
                try
                {
                    next = await SearchWaitingAsync(stoppingToken) ? LearningCheck : null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Couldn't look for the tracks of the mixes that wait. Trying again in {Delay}.", RetryDelay);
                    next = RetryDelay;
                }
                await WaitAsync(next, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Searches every mix that can be. True when some still wait for the library.</summary>
    public async Task<bool> SearchWaitingAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                var mixes = await With(s => s.ReleaseAsync(_told, stoppingToken));
                foreach (var trackId in mixes.Released) await events.Changed(trackId);
                if (mixes.StillWaiting) learning.Hurry();
                if (await With(s => s.NextAsync(stoppingToken)) is not { } mix) return mixes.StillWaiting;
                await SearchAsync(mix, stoppingToken);
            }
        }
        finally
        {
            _index = null;
        }
    }

    private async Task SearchAsync(MixToSearch mix, CancellationToken stoppingToken)
    {
        await events.Changed(mix.TrackId);
        logger.LogInformation("Finding the tracks in {Title}", mix.Title);
        var clock = Stopwatch.StartNew();
        try
        {
            _index ??= await identifier.LoadIndexAsync();
            var result = await identifier.IdentifyAsync(mix.Path, new MixSearchOptions(Threads: Math.Max(1, Environment.ProcessorCount / 2)),
                index: _index, progress: Tell, cancellationToken: stoppingToken);
            var found = await With(async s =>
            {
                var tunes = await s.BuildAsync(result);
                await s.SaveAsync(mix, tunes);
                return tunes;
            });
            logger.LogInformation("Found {Known} of {Total} tracks in {Title} in {Seconds} s. {Maybe} are a maybe.",
                found.Count(IsFound), found.Count, mix.Title, (int)clock.Elapsed.TotalSeconds, found.Count(t => t.Maybe));
        }
        catch (InferenceException ex)
        {
            logger.LogWarning("Couldn't find the tracks in {Path}: {Error}", mix.Path, ex.Message);
            await With(s => s.FailAsync(mix, MixState.Failed));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Couldn't look for the tracks in {Title}", mix.Title);
            await With(s => s.FailAsync(mix, MixState.SearchFailed));
        }
        finally
        {
            queue.InSearch = null;
        }
        await events.Changed(mix.TrackId);

        async Task Tell(MixPart part)
        {
            var tunes = await With(s => s.BuildAsync(part.SoFar));
            var progress = new MixProgressDto { Percent = part.Percent, Found = tunes.Count(IsFound) };
            queue.InSearch = new MixInSearch(mix.TrackId, progress);
            await events.Moved(mix.TrackId, progress);
        }
    }

    private static bool IsFound(FoundTune tune) => tune is { Track: not null, Maybe: false };

    private async Task WaitAsync(TimeSpan? most, CancellationToken stoppingToken)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var woken = queue.WaitAsync(wait.Token);
        if (most is { } delay) await Task.WhenAny(woken, Task.Delay(delay, timeProvider, wait.Token));
        else await woken;
        await wait.CancelAsync();
        stoppingToken.ThrowIfCancellationRequested();
    }

    private async Task<T> With<T>(Func<MixSearches, Task<T>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<MixSearches>());
    }

    private Task With(Func<MixSearches, Task> work) => With(async s =>
    {
        await work(s);
        return true;
    });
}
