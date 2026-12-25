using System.Collections.Concurrent;
using Coral.Api.Workers;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Database.Models;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>The host stops while a track is analysed: the models and databases must stay until the track is done.</summary>
public class EmbeddingWorkerStopTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>An analysis that can't be cut short: it goes on until <see cref="Finish"/>.</summary>
    private sealed class BusyAnalyser : ITrackAnalyser
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<TrackAnalysis> Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Path { get; private set; }

        public Task<TrackAnalysis> RunAnalysis(string filePath, double durationSeconds, CancellationToken cancellationToken = default)
        {
            Path = filePath;
            Started.TrySetResult();
            return Finish.Task;
        }
    }

    private sealed record Setup(IHost Host, CoralDbContext Library, BusyAnalyser Analyser, IEmbeddingService Embeddings, ErrorLog Log);

    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Errors { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Errors.Enqueue(formatter(state, exception));
        }

        public void Dispose() { }
    }

    /// <param name="renamed">The file's name in the library now; the job was queued with /music/busy.flac.</param>
    private static async Task<Setup> Analysing(string renamed = "/music/busy.flac")
    {
        var builder = Host.CreateApplicationBuilder();
        var log = new ErrorLog();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(log);
        var analyser = new BusyAnalyser();
        var embeddings = Substitute.For<IEmbeddingService>();
        var channel = new EmbeddingChannel();
        builder.Services.AddOptions<ServerConfiguration>().Configure(c => c.Inference.MaxConcurrentInstances = 1);
        builder.Services.AddSingleton<IEmbeddingChannel>(channel);
        builder.Services.AddSingleton(embeddings);
        builder.Services.AddSingleton(Substitute.For<IEmbeddingModelDownloader>());
        builder.Services.AddSingleton<ITrackAnalyser>(analyser);
        builder.Services.AddSingleton(TimeProvider.System);
        var database = EmptyDatabase.Open();
        builder.Services.AddDbContext<CoralDbContext>(o => o.UseSqlite(database));
        builder.Services.AddScoped(_ => Substitute.For<IScanReporter>());
        builder.Services.AddSingleton<Coral.Services.Mixes.LibraryLearning>();
        builder.Services.AddSingleton<EmbeddingWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<EmbeddingWorker>());
        var host = builder.Build();
        var library = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite(database).Options);
        var id = Guid.NewGuid();
        library.Tracks.Add(new Track
        {
            Id = id, Title = "Busy", Album = new Album { Name = "Busy" },
            AudioFile = new AudioFile { FilePath = renamed, AudioMetadata = new AudioMetadata { Codec = "flac" }, Library = new MusicLibrary { LibraryPath = "/music" } },
        });
        await library.SaveChangesAsync();
        await host.StartAsync();
        await channel.GetWriter().WriteAsync(new EmbeddingJob(new Track
        {
            Id = id, Title = "Busy", DurationInSeconds = 90, AudioFile = new AudioFile { FilePath = "/music/busy.flac" },
        }, null));
        await analyser.Started.Task.WaitAsync(Limit);
        return new Setup(host, library, analyser, embeddings, log);
    }

    [Fact]
    public async Task TheStopWaitsForTheTrack()
    {
        var s = await Analysing();
        using var host = s.Host;
        var stop = host.StopAsync();
        // The worker has been told to stop once its execution token is cancelled; it still has the track.
        var worker = host.Services.GetRequiredService<EmbeddingWorker>();
        Assert.False(worker.ExecuteTask!.IsCompleted);
        Assert.NotSame(stop, await Task.WhenAny(stop, Task.Delay(TimeSpan.FromMilliseconds(300))));

        s.Analyser.Finish.SetResult(new TrackAnalysis([1f], null, null));
        await stop.WaitAsync(Limit);
        Assert.Equal(0, worker.InFlight);
        // Too late to store all of it: the next start analyses the track again.
        await s.Embeddings.DidNotReceive().InsertEmbeddingAsync(Arg.Any<Guid>(), Arg.Any<float[]>());
    }

    [Fact]
    public async Task AnAnalysisCutShortIsNotAFailure()
    {
        var s = await Analysing();
        using var host = s.Host;
        var stop = host.StopAsync();
        s.Analyser.Finish.SetException(new OperationCanceledException("Coral is closing."));
        await stop.WaitAsync(Limit);
        await s.Embeddings.DidNotReceive().RecordFailedEmbeddingAsync(Arg.Any<Guid>(), Arg.Any<string>());
    }

    [Fact]
    public async Task AFileRenamedWhileItWaited_IsReadUnderItsNewName()
    {
        var s = await Analysing("/music/renamed.flac");
        using var host = s.Host;
        Assert.Equal("/music/renamed.flac", s.Analyser.Path);
        s.Analyser.Finish.SetResult(new TrackAnalysis([1f], null, null));
        await host.StopAsync().WaitAsync(Limit);
    }

    [Fact]
    public async Task AFileRenamedWhileItIsRead_IsNotAFailure()
    {
        var s = await Analysing();
        using var host = s.Host;
        await s.Library.AudioFiles.ExecuteUpdateAsync(set => set.SetProperty(f => f.FilePath, "/music/renamed.flac"));
        s.Analyser.Finish.SetException(new FileNotFoundException("/music/busy.flac"));
        await host.StopAsync().WaitAsync(Limit);
        await s.Embeddings.DidNotReceive().RecordFailedEmbeddingAsync(Arg.Any<Guid>(), Arg.Any<string>());
    }

    [Fact]
    public async Task ACancellationWithoutAStopIsAFailure()
    {
        var s = await Analysing();
        using var host = s.Host;
        var recorded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Embeddings.RecordFailedEmbeddingAsync(Arg.Any<Guid>(), "A time limit passed.").Returns(_ =>
        {
            recorded.SetResult();
            return Task.CompletedTask;
        });
        s.Analyser.Finish.SetException(new OperationCanceledException("A time limit passed."));
        await recorded.Task.WaitAsync(Limit);
        await host.StopAsync();
        Assert.Contains(s.Log.Errors, e => e.Contains("Failed to get embeddings for track: /music/busy.flac"));
    }

    [Fact]
    public async Task TheFingerprintIsStoredWithTheEmbedding()
    {
        var s = await Analysing();
        using var host = s.Host;
        var stored = new TaskCompletionSource<ChromaFingerprint>(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Embeddings.InsertFingerprintAsync(Arg.Any<Guid>(), Arg.Do<ChromaFingerprint>(f => stored.TrySetResult(f)))
            .Returns(Task.CompletedTask);
        var fingerprint = new ChromaFingerprint(new byte[120], Chroma.Version);

        s.Analyser.Finish.SetResult(new TrackAnalysis([1f], null, null, Fingerprint: fingerprint));

        Assert.Same(fingerprint, await stored.Task.WaitAsync(Limit));
        await host.StopAsync();
    }

    [Fact]
    public async Task AFingerprintThatCantBeStored_IsNotAFailedTrack()
    {
        var s = await Analysing();
        using var host = s.Host;
        var tried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.Embeddings.InsertFingerprintAsync(Arg.Any<Guid>(), Arg.Any<ChromaFingerprint>())
            .Returns(_ => { tried.TrySetResult(); return Task.FromException(new IOException("disk full")); });

        s.Analyser.Finish.SetResult(new TrackAnalysis([1f], null, null, Fingerprint: new ChromaFingerprint(new byte[120], 1)));
        await tried.Task.WaitAsync(Limit);
        await host.StopAsync();

        await s.Embeddings.Received(1).InsertEmbeddingAsync(Arg.Any<Guid>(), Arg.Any<float[]>());
        await s.Embeddings.DidNotReceive().RecordFailedEmbeddingAsync(Arg.Any<Guid>(), Arg.Any<string>());
    }
}
