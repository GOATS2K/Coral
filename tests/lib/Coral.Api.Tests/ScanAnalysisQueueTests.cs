using System.Threading.Channels;
using Coral.Api.Workers;
using Coral.Database.Models;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>A scan queues each track for analysis only once the indexer has saved it.</summary>
public class ScanAnalysisQueueTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    /// <summary>Runs each job's analysis the moment it is queued, the fastest an embedding worker can be.</summary>
    private sealed class InstantAnalysis(Func<EmbeddingJob, Task> analyse) : IEmbeddingChannel
    {
        private sealed class Writer(Func<EmbeddingJob, Task> analyse) : ChannelWriter<EmbeddingJob>
        {
            public override bool TryWrite(EmbeddingJob item) => throw new NotSupportedException();
            public override ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default) => new(true);
            public override async ValueTask WriteAsync(EmbeddingJob item, CancellationToken cancellationToken = default) =>
                await analyse(item);
        }

        public ChannelWriter<EmbeddingJob> GetWriter() => new Writer(analyse);
        public ChannelReader<EmbeddingJob> GetReader() => throw new NotSupportedException();
    }

    private static readonly TrackAnalysis Analysis = new([], new KeyEstimate(9, true, 1f), new Mood(0.6f, 0.3f, 0.2f));

    [Fact]
    public async Task CreatedTrack_AnalysedAtOnce_KeepsItsKeyAndMood()
    {
        // arrange
        var context = TestDatabase.Context;
        var library = new MusicLibrary
        {
            Id = Guid.NewGuid(),
            LibraryPath = TestDataRepository.NeptuneDiscovery.LibraryPath,
            AudioFiles = new List<AudioFile>(),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            LastScan = DateTime.MinValue,
        };
        context.MusicLibraries.Add(library);
        await context.SaveChangesAsync();

        var indexer = new IndexerService(context,
            new SearchService(context, Substitute.For<IFavoritedMappingHelper>()),
            Substitute.For<ILogger<IndexerService>>(),
            new ArtworkService(context, Substitute.For<ILogger<ArtworkService>>()),
            Substitute.For<IEmbeddingService>());
        var scanner = new DirectoryScanner(context, Substitute.For<ILogger<DirectoryScanner>>());
        var reporter = Substitute.For<IScanReporter>();
        var analysed = 0;
        var channel = new InstantAnalysis(async job =>
        {
            analysed++;
            await TrackAnalysisStore.SaveAsync(context, job.Track.Id, Analysis, NullLogger.Instance);
        });

        // act
        await ScanWorker.IndexAndQueueAnalysis(indexer, scanner.ScanLibrary(library, incremental: false), library,
            reporter, channel, Guid.NewGuid(), NullLogger.Instance, CancellationToken.None);

        // assert
        context.ChangeTracker.Clear();
        var tracks = await context.Tracks.Where(t => t.AudioFile.LibraryId == library.Id).ToListAsync();
        Assert.NotEmpty(tracks);
        Assert.Equal(tracks.Count, analysed);
        reporter.Received(tracks.Count).EmbeddingQueued(Arg.Any<Guid?>());
        Assert.All(tracks, t =>
        {
            Assert.Equal("8A", t.MusicalKey);
            Assert.Equal(MusicalKeySource.Estimated, t.MusicalKeySource);
            Assert.Equal(0.6f, t.MoodAggressive);
            Assert.Equal(0.3f, t.MoodRelaxed);
            Assert.Equal(0.2f, t.MoodHappy);
        });
    }

    /// <summary>Yields two created tracks, a saved batch, then one more, and notes how many were queued at each step.</summary>
    private sealed class BatchIndexer(Func<int> queued) : IIndexerService
    {
        public List<int> QueuedAfterEachEvent { get; } = new();

        public async IAsyncEnumerable<IndexEvent> IndexDirectoryGroups(IAsyncEnumerable<DirectoryGroup> directoryGroups,
            MusicLibrary library, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            foreach (var indexEvent in new[]
                     {
                         Created("a"), Created("b"), new IndexEvent(IndexerOperation.BatchSaved, string.Empty, null), Created("c"),
                     })
            {
                yield return indexEvent;
                QueuedAfterEachEvent.Add(queued());
            }
        }

        public Task FinalizeIndexing(MusicLibrary library, CancellationToken cancellationToken = default)
        {
            QueuedAfterEachEvent.Add(queued());
            return Task.CompletedTask;
        }

        public Task<AlbumJoinResult> JoinAlbums(MusicLibrary library, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<IndexEvent> RegroupLooseFiles(MusicLibrary library, Func<int, Task>? counted = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AlbumCounts?> CountAlbums(Guid libraryId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        private static IndexEvent Created(string name) => new(IndexerOperation.Create, $"/music/{name}.flac",
            new Track { Id = Guid.NewGuid(), Title = name, AudioFile = new AudioFile { FilePath = $"/music/{name}.flac" } });

        public Task RemoveLibrary(MusicLibrary library) => throw new NotSupportedException();
        public Task<bool> TakeInFoldersInside(MusicLibrary library, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteTrack(string filePath) => throw new NotSupportedException();
        public Task HandleRename(string oldPath, string newPath) => throw new NotSupportedException();
    }

    [Fact]
    public async Task CreatedTracks_AreQueuedWhenTheirBatchIsSaved()
    {
        // arrange
        var channel = new EmbeddingChannel();
        var indexer = new BatchIndexer(() => channel.GetReader().Count);
        var reporter = Substitute.For<IScanReporter>();

        // act
        await ScanWorker.IndexAndQueueAnalysis(indexer, AsyncEnumerable.Empty<DirectoryGroup>(), new MusicLibrary(),
            reporter, channel, Guid.NewGuid(), NullLogger.Instance, CancellationToken.None);

        // assert: none before the batch is saved, two after it, the last one after FinalizeIndexing
        Assert.Equal(new[] { 0, 0, 2, 2, 2 }, indexer.QueuedAfterEachEvent);
        Assert.Equal(3, channel.GetReader().Count);
        reporter.Received(3).EmbeddingQueued(Arg.Any<Guid?>());
    }
}
