using System.Collections.Concurrent;
using Coral.Api.Workers;
using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.Services.Mixes;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>Mixes wait until every track has a fingerprint, then are searched one by one.</summary>
public class MixWorkerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly IEmbeddingService _store = Substitute.For<IEmbeddingService>();
    private readonly IMixIdentifier _identifier = Substitute.For<IMixIdentifier>();
    private readonly IChromaReader _reader = Substitute.For<IChromaReader>();
    private readonly MixQueue _queue = new();
    private readonly IMixEvents _events = Substitute.For<IMixEvents>();
    private readonly ConcurrentDictionary<Guid, bool> _fingerprints = [];
    private readonly string _file = Path.GetTempFileName();
    private ServiceProvider _services = null!;
    private LibraryLearning _learning = null!;
    private bool _playing;

    private static readonly MixResult Nothing = new(3600, [], [], [], new MixTimes(default, default, default, default));

    /// <summary>Two hour-long mixes that wait, and one file that every track has.</summary>
    private async Task<MixWorker> Start(MixState state = MixState.Learning)
    {
        var db = TestDatabase.Context;
        _services = new ServiceCollection().AddSingleton(db).AddScoped<MixSearches>()
            .AddSingleton(sp => new LibraryLearning(_store, sp.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System) { StoreClosed = () => false })
            .AddSingleton<ILogger<MixSearches>>(NullLogger<MixSearches>.Instance).BuildServiceProvider();
        _learning = _services.GetRequiredService<LibraryLearning>();
        _store.GetFingerprintedTrackIdsAsync(Chroma.Version).Returns(_ => _fingerprints.Keys.ToHashSet());
        _store.InsertFingerprintAsync(Arg.Any<Guid>(), Arg.Any<ChromaFingerprint>()).Returns(call => { _fingerprints[call.Arg<Guid>()] = true; return Task.CompletedTask; });
        _reader.FingerprintAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ChromaFingerprint(new byte[120], Chroma.Version));
        _identifier.IdentifyAsync(default!, default!).ReturnsForAnyArgs(Nothing);
        _identifier.LoadIndexAsync().ReturnsForAnyArgs(FingerprintIndex.Build([]));
        foreach (var track in new[] { TestDatabase.Believe, TestDatabase.BlankPages })
        {
            track.DurationInSeconds = 3600;
            db.MixTracklists.Add(new MixTracklist { TrackId = track.Id, DurationInSeconds = 3600, State = state });
        }
        await db.SaveChangesAsync();
        await db.AudioFiles.ExecuteUpdateAsync(s => s.SetProperty(f => f.FilePath, _file));
        db.ChangeTracker.Clear();
        return new MixWorker(_identifier, _learning, _queue, _events, _services.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System, NullLogger<MixWorker>.Instance);
    }

    private FingerprintWorker Fingerprints(TimeProvider? time = null) => new(_store, _reader, new EmbeddingWorker(Substitute.For<IEmbeddingChannel>(),
            NullLogger<EmbeddingWorker>.Instance, _services.GetRequiredService<IServiceScopeFactory>(), Substitute.For<ITrackAnalyser>(), _store,
            Substitute.For<IEmbeddingModelDownloader>(), TimeProvider.System, Substitute.For<IHostApplicationLifetime>(), _learning,
            Options.Create(new ServerConfiguration { Inference = new InferenceSettings { MaxConcurrentInstances = 3 } })),
        _services.GetRequiredService<IServiceScopeFactory>(), _learning, _queue, null!, time ?? TimeProvider.System, NullLogger<FingerprintWorker>.Instance) { Playing = () => _playing };

    private async Task KnowEveryTrack()
    {
        foreach (var id in await TestDatabase.Context.Tracks.Select(t => t.Id).ToListAsync()) _fingerprints[id] = true;
    }

    private Task<List<MixState>> States() => TestDatabase.Context.MixTracklists.AsNoTracking().Select(m => m.State).ToListAsync();

    [Fact]
    public async Task TheSearchWaits_UntilEveryTrackHasAFingerprint_AlsoWithNoEmbeddings()
    {
        // No embedding at all: sound analysis can't run on this computer
        var worker = await Start();
        Assert.True(await worker.SearchWaitingAsync(default));
        Assert.All(await States(), s => Assert.Equal(MixState.Learning, s));
        await _learning.WantedAsync(new CancellationTokenSource(1000).Token); // it asked for the fingerprints

        await Fingerprints().LearnAllAsync(default);
        await _queue.WaitAsync(new CancellationTokenSource(1000).Token); // and is told when they are made

        Assert.False(await worker.SearchWaitingAsync(default));
        Assert.All(await States(), s => Assert.Equal(MixState.Ready, s));
        await _identifier.Received(1).LoadIndexAsync();
    }

    [Fact]
    public async Task ABrokenFile_DoesntHoldTheSearch()
    {
        var worker = await Start();
        _reader.FingerprintAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<ChromaFingerprint>(_ => throw new InferenceException("not audio", _file));
        await Fingerprints().LearnAllAsync(default);
        Assert.False(await worker.SearchWaitingAsync(default));
        Assert.All(await States(), s => Assert.Equal(MixState.Ready, s));
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)] // playback comes first
    public async Task Fingerprints_AreMadeAFewAtOnce_AndOneAtATimeWhileSomebodyPlays(bool playing, int atOnce)
    {
        await Start();
        _playing = playing;
        var (running, most) = (0, 0);
        _reader.FingerprintAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            var now = Interlocked.Increment(ref running);
            most = Math.Max(most, now);
            await Task.Delay(50);
            Interlocked.Decrement(ref running);
            return new ChromaFingerprint(new byte[120], Chroma.Version);
        });
        await Fingerprints().LearnAllAsync(default);
        Assert.Equal(atOnce, most);
        Assert.True((await _learning.ReadAsync()).Complete);
    }

    [Fact]
    public async Task AMixThatWaitsDuringTheHourlyPass_EndsIt_AndTheRestIsMadeAFewAtOnce()
    {
        await Start();
        var ids = await TestDatabase.Context.Tracks.Where(t => t.DurationInSeconds >= 60 && t.DurationInSeconds <= 900).Select(t => t.Id).ToListAsync();
        _store.GetTrackIdsWithoutFingerprintAsync(Chroma.Version).Returns(ids);
        var (running, calls, most) = (0, 0, 0);
        _reader.FingerprintAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            // The user makes a tracklist while the pass is at its second track
            if (Interlocked.Increment(ref calls) == 2)
            {
                Assert.Equal(1, most);
                _learning.Hurry();
            }
            await Task.Delay(50);
            Interlocked.Decrement(ref running);
            return new ChromaFingerprint(new byte[120], Chroma.Version);
        });

        var time = new FakeTimeProvider();
        var worker = Fingerprints(time);
        await worker.StartAsync(default);
        // No hour passes: only the first minute
        for (var i = 0; i < 200 && calls == 0; i++, await Task.Delay(10)) time.Advance(TimeSpan.FromSeconds(10));
        for (var i = 0; i < 500 && _fingerprints.Count < ids.Count; i++) await Task.Delay(10);
        await worker.StopAsync(default);

        Assert.Equal((ids.Count, 3), (_fingerprints.Count, most));
        Assert.Equal(ids.Count, calls);
    }

    [Fact]
    public async Task AFaultOfCoralsOwn_NeverBlamesTheFile()
    {
        var worker = await Start(MixState.Waiting);
        await KnowEveryTrack();
        _identifier.LoadIndexAsync().ReturnsForAnyArgs<FingerprintIndex>(_ => throw new InvalidOperationException("Out of Memory Error"));
        await worker.SearchWaitingAsync(default);
        Assert.All(await States(), s => Assert.Equal(MixState.SearchFailed, s));
    }

    [Fact]
    public async Task OneMixAtATime_AndAFileThatCantBeReadFailsAlone()
    {
        var worker = await Start(MixState.Waiting);
        await KnowEveryTrack();
        var (running, most, calls) = (0, 0, 0);
        _identifier.IdentifyAsync(default!, default!).ReturnsForAnyArgs(async _ =>
        {
            most = Math.Max(most, ++running);
            await Task.Delay(20);
            running--;
            return ++calls == 1 ? throw new InferenceException("not audio", _file) : Nothing;
        });
        await worker.SearchWaitingAsync(default);
        Assert.Equal(1, most);
        Assert.Equal([MixState.Ready, MixState.Failed], (await States()).Order());
    }

    [Fact]
    public async Task ASearchTellsTheTracksFoundSoFar()
    {
        var worker = await Start(MixState.Waiting);
        await KnowEveryTrack();
        var track = TestDatabase.Believe.Id;
        var steps = Enumerable.Range(0, 4).Select(i => new StepScores(i, i * 15, i * 15 + 20, [new TrackScore(0, 0.995f, 1, false, i * 15)])).ToList();
        var soFar = Nothing with { DurationSeconds = 65, Steps = steps, TrackIds = [track], Segments = [new MixSegment(0, 65, [new MixCandidate(track, 0.995f, 1, false, 0)])] };
        MixInSearch? during = null;
        _identifier.IdentifyAsync(default!, default!).ReturnsForAnyArgs(async call =>
        {
            await call.Arg<Func<MixPart, Task>>()(new MixPart(soFar, 45));
            during = _queue.InSearch;
            return Nothing;
        });
        await worker.SearchWaitingAsync(default);
        Assert.Equal(new MixProgressDto { Percent = 45, Found = 1 }, during?.Progress);
        await _events.Received(1).Moved(during!.TrackId, during.Progress);
        Assert.Null(_queue.InSearch);
    }

    [Fact]
    public async Task AfterARestart_AStoppedSearchRunsAgain()
    {
        var worker = await Start(MixState.Searching);
        await KnowEveryTrack();
        await worker.StartAsync(default);
        for (var i = 0; i < 200 && _identifier.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IMixIdentifier.IdentifyAsync)) < 2; i++)
            await Task.Delay(25);
        await worker.StopAsync(default);
        Assert.Equal(2, _identifier.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IMixIdentifier.IdentifyAsync)));
    }
}
