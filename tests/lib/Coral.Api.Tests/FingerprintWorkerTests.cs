using Coral.Api.Workers;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.Services.Mixes;
using Coral.TestProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>Tracks analysed before fingerprints get one, one at a time.</summary>
public class FingerprintWorkerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private static readonly ChromaFingerprint Made = new(new byte[120], Chroma.Version);

    private sealed record Setup(FingerprintWorker Worker, IEmbeddingService Store, IChromaReader Reader);

    private Setup Worker()
    {
        var store = Substitute.For<IEmbeddingService>();
        var reader = Substitute.For<IChromaReader>();
        reader.FingerprintAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Made);
        var services = new ServiceCollection().AddSingleton<CoralDbContext>(TestDatabase.Context).BuildServiceProvider();
        var learning = new LibraryLearning(store, services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var analysis = new EmbeddingWorker(Substitute.For<IEmbeddingChannel>(), NullLogger<EmbeddingWorker>.Instance,
            services.GetRequiredService<IServiceScopeFactory>(), Substitute.For<ITrackAnalyser>(), store,
            Substitute.For<IEmbeddingModelDownloader>(), TimeProvider.System, Substitute.For<IHostApplicationLifetime>(), learning,
            Options.Create(new ServerConfiguration()));
        var worker = new FingerprintWorker(store, reader, analysis, services.GetRequiredService<IServiceScopeFactory>(),
            learning, new MixQueue(), null!, TimeProvider.System, NullLogger<FingerprintWorker>.Instance);
        return new Setup(worker, store, reader);
    }

    [Fact]
    public async Task TracksWithoutAFingerprint_GetOne_AndMissingFilesAreSkipped()
    {
        var file = Path.GetTempFileName();
        try
        {
            var track = TestDatabase.Believe;
            track.AudioFile.FilePath = file;
            await TestDatabase.Context.SaveChangesAsync();
            var offline = TestDatabase.BlankPages; // its file is not on this computer
            var (worker, store, reader) = Worker();
            store.GetTrackIdsWithoutFingerprintAsync(Chroma.Version).Returns([track.Id, offline.Id, Guid.NewGuid()]);

            await worker.FingerprintAllAsync(CancellationToken.None);

            await store.Received(1).InsertFingerprintAsync(track.Id, Made);
            await store.Received(1).InsertFingerprintAsync(Arg.Any<Guid>(), Arg.Any<ChromaFingerprint>());
            await reader.Received(1).FingerprintAsync(file, Arg.Any<CancellationToken>());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task ATrackThatCantBeRead_IsLeftUntilTheNextStart()
    {
        var file = Path.GetTempFileName();
        try
        {
            TestDatabase.Believe.AudioFile.FilePath = file;
            await TestDatabase.Context.SaveChangesAsync();
            var (worker, store, reader) = Worker();
            store.GetTrackIdsWithoutFingerprintAsync(Chroma.Version).Returns([TestDatabase.Believe.Id]);
            reader.FingerprintAsync(file, Arg.Any<CancellationToken>())
                .Returns(Task.FromException<ChromaFingerprint>(new InferenceException("not audio", file)));

            await worker.FingerprintAllAsync(CancellationToken.None);
            await worker.FingerprintAllAsync(CancellationToken.None);

            await reader.Received(1).FingerprintAsync(file, Arg.Any<CancellationToken>());
            await store.DidNotReceive().InsertFingerprintAsync(Arg.Any<Guid>(), Arg.Any<ChromaFingerprint>());
        }
        finally
        {
            File.Delete(file);
        }
    }
}
