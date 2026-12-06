using System.Diagnostics;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Microsoft.Extensions.Options;

namespace Coral.Api.Workers;

public class EmbeddingWorker : BackgroundService
{
    /// <summary>Tracks shorter than this aren't analysed.</summary>
    public const int MinDurationSeconds = 60;

    /// <summary>Tracks longer than this aren't analysed.</summary>
    public const int MaxDurationSeconds = 60 * 15;

    private int _inFlight;

    /// <summary>Tracks waiting for or undergoing analysis right now. 0 when sound analysis is idle.</summary>
    public int InFlight => Volatile.Read(ref _inFlight);

    private readonly IEmbeddingChannel _channel;
    private readonly ILogger<EmbeddingWorker> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly InferenceService _inferenceService;
    private readonly IEmbeddingService _embeddingService;
    private SemaphoreSlim _semaphore;

    public EmbeddingWorker(
        IEmbeddingChannel channel,
        ILogger<EmbeddingWorker> logger,
        IServiceScopeFactory scopeFactory,
        InferenceService inferenceService,
        IEmbeddingService embeddingService,
        IOptions<ServerConfiguration> config)
    {
        _channel = channel;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _inferenceService = inferenceService;
        _embeddingService = embeddingService;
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

        await _inferenceService.EnsureModelExists();

        try
        {
            if (EmbeddingService.Unavailable != null)
                _logger.LogWarning("Tracks won't be analysed: {Problem}", EmbeddingService.Unavailable);
            await foreach (var job in _channel.GetReader().ReadAllAsync(stoppingToken))
            {
                // Its result couldn't be stored, so the analysis would only be repeated after a fix
                if (EmbeddingService.Unavailable != null)
                    continue;
                _ = Task.Run(async () => await GetEmbeddings(stoppingToken, job), stoppingToken);
            }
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

    private async Task GetEmbeddings(CancellationToken stoppingToken, EmbeddingJob job)
    {
        Interlocked.Increment(ref _inFlight);
        try
        {
            await GetEmbeddingsCore(stoppingToken, job);
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    private async Task GetEmbeddingsCore(CancellationToken stoppingToken, EmbeddingJob job)
    {
        var track = job.Track;
        var sw = Stopwatch.StartNew();

        await using var scope = _scopeFactory.CreateAsyncScope();
        var reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();

        var semaphore = _semaphore;
        await semaphore.WaitAsync(stoppingToken);
        try
        {
            switch (track.DurationInSeconds)
            {
                case < MinDurationSeconds:
                    _logger.LogWarning("Skipping getting embeddings for track: {FilePath}, track too short.",
                        track.AudioFile.FilePath);
                    return;
                case > MaxDurationSeconds:
                    _logger.LogWarning("Skipping getting embeddings for track: {FilePath}, track too long.",
                        track.AudioFile.FilePath);
                    return;
            }

            if (await _embeddingService.HasEmbeddingAsync(track.Id))
            {
                _logger.LogDebug("Embedding already exists for track {FilePath}", track.AudioFile.FilePath);
                return;
            }

            if (await _embeddingService.HasFailedEmbeddingAsync(track.Id))
            {
                _logger.LogDebug("Skipping previously failed embedding for track {FilePath}", track.AudioFile.FilePath);
                return;
            }

            var embeddings = await _inferenceService.RunInference(track.AudioFile.FilePath, stoppingToken);
            await _embeddingService.InsertEmbeddingAsync(track.Id, embeddings);

            _logger.LogInformation("Stored embeddings for track {FilePath} in {Time:F2}s",
                track.AudioFile.FilePath, sw.Elapsed.TotalSeconds);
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
            semaphore.Release();
            await reporter.ReportEmbeddingCompleted(job.RequestId);
        }
    }
}