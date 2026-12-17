using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Microsoft.Extensions.Options;

namespace Coral.Api.Workers;

public class EmbeddingWorker : BackgroundService
{
    /// <summary>Tracks shorter than this aren't analysed.</summary>
    public const int MinDurationSeconds = AnalysisRequests.MinDurationSeconds;

    /// <summary>Tracks longer than this aren't analysed.</summary>
    public const int MaxDurationSeconds = AnalysisRequests.MaxDurationSeconds;

    private int _inFlight;

    /// <summary>Tracks waiting for or undergoing analysis right now. 0 when sound analysis is idle.</summary>
    public int InFlight => Volatile.Read(ref _inFlight);

    private readonly IEmbeddingChannel _channel;
    private readonly ILogger<EmbeddingWorker> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly InferenceService _inferenceService;
    private readonly IEmbeddingService _embeddingService;
    private readonly IEmbeddingModelDownloader _modelDownloader;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<Guid, byte> _activeTrackIds = new();
    private SemaphoreSlim _semaphore;

    public EmbeddingWorker(
        IEmbeddingChannel channel,
        ILogger<EmbeddingWorker> logger,
        IServiceScopeFactory scopeFactory,
        InferenceService inferenceService,
        IEmbeddingService embeddingService,
        IEmbeddingModelDownloader modelDownloader,
        TimeProvider timeProvider,
        IOptions<ServerConfiguration> config)
    {
        _channel = channel;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _inferenceService = inferenceService;
        _embeddingService = embeddingService;
        _modelDownloader = modelDownloader;
        _timeProvider = timeProvider;
        MaxConcurrentInstances = config.Value.Inference.MaxConcurrentInstances;
        _semaphore = new SemaphoreSlim(MaxConcurrentInstances);
    }

    /// <summary>How many tracks are analysed at once: the configured value, or the last one set through onboarding.</summary>
    public int MaxConcurrentInstances { get; private set; }

    /// <summary>
    /// Updates the concurrency limit. Called by OnboardingController.
    /// In-flight operations will continue using the previous semaphore until they complete.
    /// </summary>
    public void UpdateConcurrency(int maxConcurrentInstances)
    {
        _logger.LogInformation("Updating inference concurrency to {Count}", maxConcurrentInstances);
        MaxConcurrentInstances = maxConcurrentInstances;
        _semaphore = new SemaphoreSlim(maxConcurrentInstances);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Embedding worker started!");

        if (!await EnsureModelWithRetriesAsync(stoppingToken))
            return;

        var prefetched = Channel.CreateBounded<EmbeddingJob>(new BoundedChannelOptions(SequentialFilePrefetcher.DefaultAhead)
        {
            SingleWriter = true,
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

        var prefetcher = PrefetchLoopAsync(prefetched.Writer, stoppingToken);
        var dispatcher = DispatchLoopAsync(prefetched.Reader, stoppingToken);

        try
        {
            await Task.WhenAll(prefetcher, dispatcher);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is shutting down. Nothing is logged here: by now the logging providers may be disposed
            // (EventLog on Windows throws ObjectDisposedException).
            return;
        }

        if (!stoppingToken.IsCancellationRequested)
            _logger.LogWarning("Embedding worker stopped: its queue was closed.");
    }

    /// <summary>First wait after a failed model download; it doubles after each failure, up to <see cref="MaxRetryDelay"/>.</summary>
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromHours(1);

    /// <summary>
    /// Downloads the model, retrying with backoff until it's there. A failure must not escape ExecuteAsync: that
    /// stops the whole host. Queued jobs wait in the channel meanwhile. False when the host is shutting down.
    /// </summary>
    private async Task<bool> EnsureModelWithRetriesAsync(CancellationToken stoppingToken)
    {
        var delay = FirstRetryDelay;
        while (true)
        {
            try
            {
                await _modelDownloader.EnsureModelExists(stoppingToken);
                return true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Couldn't get the embedding model; tracks aren't analysed until it's there. Trying again in {Delay}.",
                    delay);
            }

            try
            {
                await Task.Delay(delay, _timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }

            delay = delay * 2 > MaxRetryDelay ? MaxRetryDelay : delay * 2;
        }
    }

    private async Task PrefetchLoopAsync(ChannelWriter<EmbeddingJob> writer, CancellationToken stoppingToken)
    {
        var buffer = SequentialFilePrefetcher.CreateBuffer();
        try
        {
            if (EmbeddingService.Unavailable != null)
                _logger.LogWarning("Tracks won't be analysed: {Problem}", EmbeddingService.Unavailable);

            await foreach (var job in _channel.GetReader().ReadAllAsync(stoppingToken))
            {
                // Its result couldn't be stored, so the analysis would only be repeated after a fix.
                if (EmbeddingService.Unavailable != null)
                    continue;

                Interlocked.Increment(ref _inFlight);
                var queued = false;
                var claimed = false;
                try
                {
                    if (!await ShouldAnalyseAsync(job, () => claimed = true))
                        continue;

                    SequentialFilePrefetcher.WarmFile(job.Track.AudioFile.FilePath, buffer, stoppingToken);
                    await writer.WriteAsync(job, stoppingToken);
                    queued = true;
                }
                finally
                {
                    if (!queued)
                    {
                        if (claimed) _activeTrackIds.TryRemove(job.Track.Id, out _);
                        if (!stoppingToken.IsCancellationRequested)
                            await ReportCompletedAsync(job.RequestId);
                        Interlocked.Decrement(ref _inFlight);
                    }
                }
            }
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task DispatchLoopAsync(ChannelReader<EmbeddingJob> reader, CancellationToken stoppingToken)
    {
        await foreach (var job in reader.ReadAllAsync(stoppingToken))
        {
            var semaphore = _semaphore;
            try
            {
                await semaphore.WaitAsync(stoppingToken);
            }
            catch
            {
                _activeTrackIds.TryRemove(job.Track.Id, out _);
                Interlocked.Decrement(ref _inFlight);
                throw;
            }

            _ = Task.Run(() => RunJobAsync(stoppingToken, job, semaphore), stoppingToken);
        }
    }

    private async Task<bool> ShouldAnalyseAsync(EmbeddingJob job, Action onClaimed)
    {
        var track = job.Track;
        switch (track.DurationInSeconds)
        {
            case < MinDurationSeconds:
                _logger.LogWarning("Skipping getting embeddings for track: {FilePath}, track too short.",
                    track.AudioFile.FilePath);
                return false;
            case > MaxDurationSeconds:
                _logger.LogWarning("Skipping getting embeddings for track: {FilePath}, track too long.",
                    track.AudioFile.FilePath);
                return false;
        }

        if (!_activeTrackIds.TryAdd(track.Id, 0))
        {
            _logger.LogDebug("Embedding already in flight for track {FilePath}", track.AudioFile.FilePath);
            return false;
        }
        onClaimed();

        if (!job.Reanalyse && await _embeddingService.HasEmbeddingAsync(track.Id))
        {
            _logger.LogDebug("Embedding already exists for track {FilePath}", track.AudioFile.FilePath);
            return false;
        }

        if (await _embeddingService.HasFailedEmbeddingAsync(track.Id))
        {
            _logger.LogDebug("Skipping previously failed embedding for track {FilePath}", track.AudioFile.FilePath);
            return false;
        }

        return true;
    }

    private async Task RunJobAsync(CancellationToken stoppingToken, EmbeddingJob job, SemaphoreSlim semaphore)
    {
        var track = job.Track;
        var sw = Stopwatch.StartNew();
        try
        {
            var analysis = await _inferenceService.RunAnalysis(track.AudioFile.FilePath, track.DurationInSeconds, stoppingToken);
            await _embeddingService.InsertEmbeddingAsync(track.Id, analysis.Embedding);
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
                await TrackAnalysisStore.SaveAsync(context, track.Id, analysis, _logger, stoppingToken);
            }

            _logger.LogInformation("Stored embeddings for track {FilePath} in {Time:F2}s",
                track.AudioFile.FilePath, sw.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get embeddings for track: {Path}", track.AudioFile.FilePath);

            try
            {
                await _embeddingService.RecordFailedEmbeddingAsync(track.Id, ex.Message);
            }
            catch (Exception recordEx)
            {
                _logger.LogError(recordEx, "Failed to record embedding failure for track: {Path}", track.AudioFile.FilePath);
            }
        }
        finally
        {
            _activeTrackIds.TryRemove(track.Id, out _);
            semaphore.Release();
            if (!stoppingToken.IsCancellationRequested)
                await ReportCompletedAsync(job.RequestId);
            Interlocked.Decrement(ref _inFlight);
        }
    }

    private async Task ReportCompletedAsync(Guid? requestId)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();
        await reporter.ReportEmbeddingCompleted(requestId);
    }
}