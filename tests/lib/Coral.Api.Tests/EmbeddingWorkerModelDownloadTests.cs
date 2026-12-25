using System.Threading.Channels;
using Coral.Api.Workers;
using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>A failed embedding model download is retried with backoff and doesn't stop the host.</summary>
public class EmbeddingWorkerModelDownloadTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Fails the first <c>failures</c> calls, then succeeds. Each call is written to <see cref="Calls"/>.</summary>
    private sealed class FakeDownloader(int failures) : IEmbeddingModelDownloader
    {
        public Channel<int> Calls { get; } = Channel.CreateUnbounded<int>();
        private int _count;

        public Task EnsureModelExists(CancellationToken cancellationToken = default)
        {
            var count = Interlocked.Increment(ref _count);
            Calls.Writer.TryWrite(count);
            return count <= failures
                ? Task.FromException(new HttpRequestException("proxy said no"))
                : Task.CompletedTask;
        }
    }

    /// <summary>Signals each timer the worker creates, so the test advances time only once the wait has started.</summary>
    private sealed class SignallingTimeProvider : FakeTimeProvider
    {
        public Channel<TimeSpan> Timers { get; } = Channel.CreateUnbounded<TimeSpan>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            Timers.Writer.TryWrite(dueTime);
            return timer;
        }
    }

    private sealed record TestHost(IHost Host, EmbeddingWorker Worker, IScanReporter Reporter, IEmbeddingChannel Channel);

    private static TestHost BuildHost(IEmbeddingModelDownloader downloader, TimeProvider time, IEmbeddingService embeddings, params Guid[] trackIds)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddLibraryWith(trackIds);
        var reporter = Substitute.For<IScanReporter>();
        var channel = new EmbeddingChannel();
        builder.Services.AddOptions<ServerConfiguration>();
        builder.Services.AddSingleton<IEmbeddingChannel>(channel);
        builder.Services.AddSingleton(embeddings);
        builder.Services.AddSingleton(downloader);
        builder.Services.AddSingleton(time);
        builder.Services.AddSingleton<ITrackAnalyser>(new InferenceService(new HttpClient()));
        builder.Services.AddScoped(_ => reporter);
        builder.Services.AddSingleton<Coral.Services.Mixes.LibraryLearning>();
        builder.Services.AddSingleton<EmbeddingWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<EmbeddingWorker>());
        var host = builder.Build();
        return new TestHost(host, host.Services.GetRequiredService<EmbeddingWorker>(), reporter, channel);
    }

    private static async Task<T> Next<T>(Channel<T> channel) =>
        await channel.Reader.ReadAsync().AsTask().WaitAsync(Timeout);

    [Fact]
    public async Task FailingDownload_HostStaysUp_AndRetriesWithBackoff()
    {
        var downloader = new FakeDownloader(failures: int.MaxValue);
        var time = new SignallingTimeProvider();
        var test = BuildHost(downloader, time, Substitute.For<IEmbeddingService>());
        var lifetime = test.Host.Services.GetRequiredService<IHostApplicationLifetime>();

        await test.Host.StartAsync();
        try
        {
            Assert.Equal(1, await Next(downloader.Calls));

            Assert.Equal(TimeSpan.FromSeconds(30), await Next(time.Timers));
            time.Advance(TimeSpan.FromSeconds(29));
            Assert.False(downloader.Calls.Reader.TryRead(out _));
            time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(2, await Next(downloader.Calls));

            Assert.Equal(TimeSpan.FromMinutes(1), await Next(time.Timers));
            time.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(3, await Next(downloader.Calls));

            Assert.Equal(TimeSpan.FromMinutes(2), await Next(time.Timers));

            Assert.False(lifetime.ApplicationStopping.IsCancellationRequested);
            Assert.False(test.Worker.ExecuteTask!.IsCompleted);
        }
        finally
        {
            await test.Host.StopAsync();
        }

        // Shutting down during the wait ends the worker quietly
        Assert.True(test.Worker.ExecuteTask!.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task BackoffIsCappedAtOneHour()
    {
        var downloader = new FakeDownloader(failures: int.MaxValue);
        var time = new SignallingTimeProvider();
        var test = BuildHost(downloader, time, Substitute.For<IEmbeddingService>());

        await test.Host.StartAsync();
        try
        {
            var delays = new List<TimeSpan>();
            for (var i = 0; i < 10; i++)
            {
                var delay = await Next(time.Timers);
                delays.Add(delay);
                time.Advance(delay);
                await Next(downloader.Calls);
            }

            Assert.Equal(TimeSpan.FromMinutes(32), delays[6]);
            Assert.Equal(TimeSpan.FromHours(1), delays[7]);
            Assert.Equal(TimeSpan.FromHours(1), delays[9]);
        }
        finally
        {
            await test.Host.StopAsync();
        }
    }

    [Fact]
    public async Task DownloadSucceedsOnRetry_QueuedJobsThenRun()
    {
        var downloader = new FakeDownloader(failures: 1);
        var time = new SignallingTimeProvider();
        var embeddings = Substitute.For<IEmbeddingService>();
        embeddings.HasEmbeddingAsync(Arg.Any<Guid>()).Returns(true); // nothing to analyse, so no real inference runs
        var id = Guid.NewGuid();
        var test = BuildHost(downloader, time, embeddings, id);

        var requestId = Guid.NewGuid();
        var track = new Track
        {
            Id = id,
            Title = "Queued",
            DurationInSeconds = 180,
            AudioFile = new AudioFile { FilePath = "/music/queued.flac" },
        };
        await test.Channel.GetWriter().WriteAsync(new EmbeddingJob(track, requestId));

        await test.Host.StartAsync();
        try
        {
            await Next(downloader.Calls);
            time.Advance(await Next(time.Timers));
            Assert.Equal(2, await Next(downloader.Calls));

            var deadline = DateTime.UtcNow + Timeout;
            while (test.Reporter.ReceivedCalls().All(c => c.GetMethodInfo().Name != nameof(IScanReporter.ReportEmbeddingCompleted)))
            {
                Assert.True(DateTime.UtcNow < deadline, "The queued job never ran");
                await Task.Delay(20);
            }

            await embeddings.Received().HasEmbeddingAsync(track.Id);
            await test.Reporter.Received().ReportEmbeddingCompleted(requestId);
        }
        finally
        {
            await test.Host.StopAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrackWithEmbedding_IsAnalysedAgainOnlyWhenChanged(bool reanalyse)
    {
        var embeddings = Substitute.For<IEmbeddingService>();
        embeddings.HasEmbeddingAsync(Arg.Any<Guid>()).Returns(true);
        var id = Guid.NewGuid();
        var test = BuildHost(new FakeDownloader(failures: 0), TimeProvider.System, embeddings, id);

        var requestId = Guid.NewGuid();
        var track = new Track
        {
            Id = id,
            Title = "Changed",
            DurationInSeconds = 180,
            AudioFile = new AudioFile { FilePath = "/music/missing-changed.flac" },
        };
        await test.Channel.GetWriter().WriteAsync(new EmbeddingJob(track, requestId, reanalyse));

        await test.Host.StartAsync();
        try
        {
            var deadline = DateTime.UtcNow + Timeout;
            while (test.Reporter.ReceivedCalls().All(c => c.GetMethodInfo().Name != nameof(IScanReporter.ReportEmbeddingCompleted)))
            {
                Assert.True(DateTime.UtcNow < deadline, "The queued job never finished");
                await Task.Delay(20);
            }

            // The file doesn't exist, so an analysis that runs fails and is recorded.
            if (reanalyse)
                await embeddings.Received().RecordFailedEmbeddingAsync(track.Id, Arg.Any<string>());
            else
                await embeddings.DidNotReceive().RecordFailedEmbeddingAsync(Arg.Any<Guid>(), Arg.Any<string>());
        }
        finally
        {
            await test.Host.StopAsync();
        }
    }

    [Fact]
    public async Task ATrackThatLeftTheLibraryWhileItWaited_IsNotAnalysed()
    {
        var embeddings = Substitute.For<IEmbeddingService>();
        var test = BuildHost(new FakeDownloader(failures: 0), TimeProvider.System, embeddings);
        await test.Channel.GetWriter().WriteAsync(new EmbeddingJob(new Track
        {
            Id = Guid.NewGuid(), Title = "Gone", DurationInSeconds = 180, AudioFile = new AudioFile { FilePath = "/music/gone.flac" },
        }, Guid.NewGuid()));
        await test.Host.StartAsync();
        try
        {
            var deadline = DateTime.UtcNow + Timeout;
            while (test.Reporter.ReceivedCalls().All(c => c.GetMethodInfo().Name != nameof(IScanReporter.ReportEmbeddingCompleted)))
            {
                Assert.True(DateTime.UtcNow < deadline, "The job never ended");
                await Task.Delay(20);
            }
            await embeddings.DidNotReceiveWithAnyArgs().RecordFailedEmbeddingAsync(default, default!);
            await embeddings.DidNotReceiveWithAnyArgs().InsertEmbeddingAsync(default, default!);
        }
        finally
        {
            await test.Host.StopAsync();
        }
    }
}
