using System.Threading.Channels;
using Coral.Api.Controllers;
using Coral.Api.Workers;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>GET api/sound-analysis while tracks are analysed: for the first time, and again ("Analyse again").</summary>
public class SoundAnalysisProgressTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Writes each track it starts to <see cref="Started"/>, then waits for <see cref="Release"/>.</summary>
    private sealed class WaitingAnalyser : ITrackAnalyser
    {
        public Channel<string> Started { get; } = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _gate.TrySetResult();

        public async Task<TrackAnalysis> RunAnalysis(string filePath, double durationSeconds,
            CancellationToken cancellationToken = default)
        {
            Started.Writer.TryWrite(filePath);
            await _gate.Task.WaitAsync(cancellationToken);
            return new TrackAnalysis([1f], null, null);
        }
    }

    private sealed record TestHost(
        IHost Host, EmbeddingWorker Worker, IEmbeddingChannel Channel, IScanReporter Reporter, WaitingAnalyser Analyser);

    /// <summary>The library's analysable tracks with an embedding, as the embedding store would hold them.</summary>
    private readonly HashSet<Guid> _embeddings = [];

    private IEmbeddingService Embeddings()
    {
        var embeddings = Substitute.For<IEmbeddingService>();
        embeddings.GetAllTrackIdsWithEmbeddingsAsync().Returns(_ => new HashSet<Guid>(_embeddings));
        embeddings.GetAllFailedTrackIdsAsync().Returns(new HashSet<Guid>());
        embeddings.HasEmbeddingAsync(Arg.Any<Guid>()).Returns(c => _embeddings.Contains(c.Arg<Guid>()));
        embeddings.InsertEmbeddingAsync(Arg.Any<Guid>(), Arg.Any<float[]>())
            .Returns(c =>
            {
                _embeddings.Add(c.Arg<Guid>());
                return Task.CompletedTask;
            });
        return embeddings;
    }

    private static TestHost BuildHost(IEmbeddingService embeddings)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        var reporter = Substitute.For<IScanReporter>();
        var channel = new EmbeddingChannel();
        var analyser = new WaitingAnalyser();
        builder.Services.AddOptions<ServerConfiguration>().Configure(c => c.Inference.MaxConcurrentInstances = 1);
        builder.Services.AddSingleton<IEmbeddingChannel>(channel);
        builder.Services.AddSingleton(embeddings);
        builder.Services.AddSingleton(Substitute.For<IEmbeddingModelDownloader>());
        builder.Services.AddSingleton<ITrackAnalyser>(analyser);
        builder.Services.AddSingleton(TimeProvider.System);
        // The fake analysis finds no key or mood, so nothing is written to this database. It has no tracks.
        var database = EmptyDatabase.Open();
        builder.Services.AddDbContext<CoralDbContext>(o => o.UseSqlite(database));
        builder.Services.AddScoped(_ => reporter);
        builder.Services.AddSingleton<Coral.Services.Mixes.LibraryLearning>();
        builder.Services.AddSingleton<EmbeddingWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<EmbeddingWorker>());
        var host = builder.Build();
        return new TestHost(host, host.Services.GetRequiredService<EmbeddingWorker>(), channel, reporter, analyser);
    }

    private async Task<SoundAnalysisStatusDto> Status(TestHost test, IEmbeddingService embeddings)
    {
        var controller = new SoundAnalysisController(TestDatabase.Context, embeddings, test.Worker);
        return Assert.IsType<SoundAnalysisStatusDto>(
            Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>((await controller.GetSoundAnalysis()).Result).Value);
    }

    /// <summary>The test tracks have no file path, and the worker reads each file before it is analysed.</summary>
    private async Task GiveFilesAPath() =>
        await TestDatabase.Context.AudioFiles.ExecuteUpdateAsync(u => u
            .SetProperty(f => f.FilePath, f => "/music/missing-" + f.Id + ".flac"));

    private async Task<List<Guid>> AnalysableTrackIds() => await TestDatabase.Context.Tracks
        .Where(t => t.DurationInSeconds >= EmbeddingWorker.MinDurationSeconds
                    && t.DurationInSeconds <= EmbeddingWorker.MaxDurationSeconds)
        .Select(t => t.Id)
        .ToListAsync();

    /// <summary>Waits until the worker has taken every "Analyse again" job from the channel.</summary>
    private static async Task WaitUntilTaken(TestHost test, List<Guid> trackIds)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!trackIds.All(test.Worker.IsReanalysing))
        {
            Assert.True(DateTime.UtcNow < deadline, "The worker never took the queued jobs");
            await Task.Delay(10);
        }
    }

    private static async Task WaitForCompleted(TestHost test, int count)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (test.Reporter.ReceivedCalls()
                   .Count(c => c.GetMethodInfo().Name == nameof(IScanReporter.ReportEmbeddingCompleted)) < count
               || test.Worker.InFlight > 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The queued jobs never finished");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task AnalyseAgain_TracksCountAsRemaining_UntilTheirNewResultIsStored()
    {
        await GiveFilesAPath();
        var all = await AnalysableTrackIds();
        _embeddings.UnionWith(all);
        var album = TestDatabase.ALittleWhileLonger.Id;
        var albumTracks = await TestDatabase.Context.Tracks.CountAsync(t => t.AlbumId == album);
        Assert.InRange(albumTracks, 2, all.Count - 1);

        var embeddings = Embeddings();
        var test = BuildHost(embeddings);
        await test.Host.StartAsync();
        try
        {
            var before = await Status(test, embeddings);
            Assert.Equal(all.Count, before.TotalTracks);
            Assert.Equal(all.Count, before.AnalysedTracks);
            Assert.Equal(0, before.RemainingTracks);
            Assert.False(before.Analysing);
            Assert.Null(before.SecondsLeft);

            var requests = new AnalysisRequests(TestDatabase.Context, embeddings, test.Channel);
            Assert.Equal(albumTracks, await requests.AnalyseAlbum(album));
            await test.Analyser.Started.Reader.ReadAsync().AsTask().WaitAsync(Timeout);
            // The worker takes the queued jobs one by one, and the first can start before it has taken the last
            await WaitUntilTaken(test, await TestDatabase.Context.Tracks.Where(t => t.AlbumId == album).Select(t => t.Id).ToListAsync());

            var during = await Status(test, embeddings);
            Assert.Equal(all.Count, during.TotalTracks);
            // The speed isn't known at the start of a run.
            Assert.Null(during.SecondsLeft);
            Assert.Equal(all.Count - albumTracks, during.AnalysedTracks);
            Assert.Equal(albumTracks, during.RemainingTracks);
            Assert.Equal(0, during.FailedTracks);
            Assert.True(during.Analysing);

            test.Analyser.Release();
            await WaitForCompleted(test, albumTracks);

            var after = await Status(test, embeddings);
            Assert.Equal(all.Count, after.AnalysedTracks);
            Assert.Equal(0, after.RemainingTracks);
            Assert.False(after.Analysing);
        }
        finally
        {
            await test.Host.StopAsync();
        }
    }

    [Fact]
    public async Task FirstAnalysis_CountsAsBefore()
    {
        await GiveFilesAPath();
        var all = await AnalysableTrackIds();
        var track = TestDatabase.LilSouljah;
        _embeddings.UnionWith(all.Where(id => id != track.Id));

        var embeddings = Embeddings();
        var test = BuildHost(embeddings);
        await test.Host.StartAsync();
        try
        {
            var before = await Status(test, embeddings);
            Assert.Equal(all.Count - 1, before.AnalysedTracks);
            Assert.Equal(1, before.RemainingTracks);

            track.AudioFile.FilePath = "/music/missing-first.flac";
            await test.Channel.GetWriter().WriteAsync(new EmbeddingJob(track, null));
            await test.Analyser.Started.Reader.ReadAsync().AsTask().WaitAsync(Timeout);

            var during = await Status(test, embeddings);
            Assert.Equal(all.Count - 1, during.AnalysedTracks);
            Assert.Equal(1, during.RemainingTracks);
            Assert.True(during.Analysing);

            test.Analyser.Release();
            await WaitForCompleted(test, 1);

            var after = await Status(test, embeddings);
            Assert.Equal(all.Count, after.AnalysedTracks);
            Assert.Equal(0, after.RemainingTracks);
            Assert.False(after.Analysing);
        }
        finally
        {
            await test.Host.StopAsync();
        }
    }
}
