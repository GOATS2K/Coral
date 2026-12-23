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

        public Task<TrackAnalysis> RunAnalysis(string filePath, double durationSeconds, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            return Finish.Task;
        }
    }

    private sealed record Setup(IHost Host, BusyAnalyser Analyser, IEmbeddingService Embeddings);

    private static async Task<Setup> Analysing()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        var analyser = new BusyAnalyser();
        var embeddings = Substitute.For<IEmbeddingService>();
        var channel = new EmbeddingChannel();
        builder.Services.AddOptions<ServerConfiguration>().Configure(c => c.Inference.MaxConcurrentInstances = 1);
        builder.Services.AddSingleton<IEmbeddingChannel>(channel);
        builder.Services.AddSingleton(embeddings);
        builder.Services.AddSingleton(Substitute.For<IEmbeddingModelDownloader>());
        builder.Services.AddSingleton<ITrackAnalyser>(analyser);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddDbContext<CoralDbContext>(o => o.UseSqlite("Data Source=:memory:"));
        builder.Services.AddScoped(_ => Substitute.For<IScanReporter>());
        builder.Services.AddSingleton<EmbeddingWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<EmbeddingWorker>());
        var host = builder.Build();
        await host.StartAsync();
        await channel.GetWriter().WriteAsync(new EmbeddingJob(new Track
        {
            Id = Guid.NewGuid(), Title = "Busy", DurationInSeconds = 90, AudioFile = new AudioFile { FilePath = "/music/busy.flac" },
        }, null));
        await analyser.Started.Task.WaitAsync(Limit);
        return new Setup(host, analyser, embeddings);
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
}
