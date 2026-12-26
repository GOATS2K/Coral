using System.Threading.Channels;
using Coral.Database.Models;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>"Analyse again", and how its results are stored: tags always win over estimates.</summary>
public class AnalysisRequestsTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly IEmbeddingService _embeddings = Substitute.For<IEmbeddingService>();
    private readonly EmbeddingChannel _channel = new();

    private AnalysisRequests Requests() => new(TestDatabase.Context, _embeddings, _channel);

    private List<EmbeddingJob> Queued()
    {
        var jobs = new List<EmbeddingJob>();
        while (_channel.GetReader().TryRead(out var job)) jobs.Add(job);
        return jobs;
    }

    [Fact]
    public async Task AnalyseAlbum_QueuesItsTracksAgain_AndClearsTheirFailures()
    {
        var db = TestDatabase;
        var album = db.ALittleWhileLonger;
        var trackIds = await db.Context.Tracks.Where(t => t.AlbumId == album.Id).Select(t => t.Id).ToListAsync();

        var queued = await Requests().AnalyseAlbum(album.Id);

        Assert.Equal(trackIds.Count, queued);
        var jobs = Queued();
        Assert.Equal(trackIds.Order(), jobs.Select(j => j.Track.Id).Order());
        Assert.All(jobs, j => Assert.True(j.Reanalyse));
        Assert.All(jobs, j => Assert.NotNull(j.Track.AudioFile));
        await _embeddings.Received(1).ClearFailedEmbeddingsAsync(
            Arg.Is<IEnumerable<Guid>>(ids => ids.Order().SequenceEqual(trackIds.Order())));
    }

    [Fact]
    public async Task AnalyseAlbum_LeavesOutTracksOfTheWrongLength()
    {
        var db = TestDatabase;
        var album = db.ALittleWhileLonger;
        db.LilSouljah.DurationInSeconds = 30;
        db.Zusterliefde.DurationInSeconds = 60 * 20;
        await db.Context.SaveChangesAsync();
        var inRange = await db.Context.Tracks.CountAsync(t => t.AlbumId == album.Id) - 2;

        Assert.Equal(inRange, await Requests().AnalyseAlbum(album.Id));
        Assert.DoesNotContain(Queued(), j => j.Track.Id == db.LilSouljah.Id || j.Track.Id == db.Zusterliefde.Id);
    }

    [Fact]
    public async Task AnalyseTrack_QueuesIt()
    {
        var db = TestDatabase;

        Assert.Equal(1, await Requests().AnalyseTrack(db.LilSouljah.Id));
        Assert.Equal([db.LilSouljah.Id], Queued().Select(j => j.Track.Id));
    }

    [Fact]
    public async Task AnalyseTrack_OutOfRange_IsZero()
    {
        var db = TestDatabase;
        db.LilSouljah.DurationInSeconds = 30;
        await db.Context.SaveChangesAsync();

        Assert.Equal(0, await Requests().AnalyseTrack(db.LilSouljah.Id));
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task Unknown_IsNull()
    {
        Assert.Null(await Requests().AnalyseTrack(Guid.NewGuid()));
        Assert.Null(await Requests().AnalyseAlbum(Guid.NewGuid()));
    }

    private static TrackAnalysis Analysis(double bpm) =>
        new([], new KeyEstimate(9, true, 1f), new Mood(0.6f, 0.3f, 0.2f), new BpmEstimate(bpm, 0.5f));

    private async Task<Track> Reload(Guid id)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        return await TestDatabase.Context.Tracks.SingleAsync(t => t.Id == id);
    }

    [Fact]
    public async Task Store_KeepsATagKeyAndBpm()
    {
        var db = TestDatabase;
        var track = db.LilSouljah;
        track.MusicalKey = "1A";
        track.MusicalKeySource = MusicalKeySource.Tag;
        track.Bpm = 174;
        track.BpmSource = BpmSource.Tag;
        await db.Context.SaveChangesAsync();

        await TrackAnalysisStore.SaveAsync(db.Context, track.Id, Analysis(120), NullLogger.Instance);

        var saved = await Reload(track.Id);
        Assert.Equal("1A", saved.MusicalKey);
        Assert.Equal(174, saved.Bpm);
        Assert.Equal(BpmSource.Tag, saved.BpmSource);
        Assert.Equal(0.6f, saved.MoodAggressive);
    }

    [Fact]
    public async Task Store_ReplacesAnEstimate()
    {
        var db = TestDatabase;
        var track = db.LilSouljah;
        track.Bpm = 100;
        track.BpmSource = BpmSource.Estimated;
        await db.Context.SaveChangesAsync();

        await TrackAnalysisStore.SaveAsync(db.Context, track.Id, Analysis(128), NullLogger.Instance);

        var saved = await Reload(track.Id);
        Assert.Equal(128, saved.Bpm);
        Assert.Equal(BpmSource.Estimated, saved.BpmSource);
        Assert.Equal(MusicalKeySource.Estimated, saved.MusicalKeySource);
    }

    [Fact]
    public async Task Store_WritesTheBpmAsTheAlbumsTagsReadIt()
    {
        var db = TestDatabase;
        var others = await db.Context.Tracks
            .Where(t => t.AlbumId == db.ALittleWhileLonger.Id && t.Id != db.LilSouljah.Id)
            .ToListAsync();
        foreach (var other in others.Take(3))
        {
            other.Bpm = 174;
            other.BpmSource = BpmSource.Tag;
        }
        await db.Context.SaveChangesAsync();

        await TrackAnalysisStore.SaveAsync(db.Context, db.LilSouljah.Id, Analysis(87), NullLogger.Instance);

        Assert.Equal(174, (await Reload(db.LilSouljah.Id)).Bpm);
    }

    [Fact]
    public async Task Store_TakesTheFasterTempo_WhenTheAlbumsTagsAgree()
    {
        var db = TestDatabase;
        var others = await db.Context.Tracks
            .Where(t => t.AlbumId == db.ALittleWhileLonger.Id && t.Id != db.LilSouljah.Id)
            .ToListAsync();
        foreach (var other in others.Take(3))
        {
            other.Bpm = 175;
            other.BpmSource = BpmSource.Tag;
        }
        await db.Context.SaveChangesAsync();

        // Drum and bass estimated at 2/3 of its tempo, with the right tempo as the faster one.
        var analysis = Analysis(116.7) with { Bpm = new BpmEstimate(116.7, 0.5f, Faster: 175) };
        await TrackAnalysisStore.SaveAsync(db.Context, db.LilSouljah.Id, analysis, NullLogger.Instance);

        Assert.Equal(175, (await Reload(db.LilSouljah.Id)).Bpm);
    }

    [Fact]
    public async Task Store_TakesTheFasterTempo_WhenTheArtistsOtherAlbumsAgree()
    {
        var db = TestDatabase;
        db.LilSouljah.Genre = null;
        // Three tracks by the same artist on an album of their own; the album of LilSouljah has no tags.
        var otherAlbum = new Album { Name = "Another album", Artists = [], Tracks = [] };
        foreach (var other in new[] { db.Zusterliefde, db.GimmeASec, db.OldTimesSake })
        {
            other.Album = otherAlbum;
            other.Bpm = 175;
            other.BpmSource = BpmSource.Tag;
        }
        await db.Context.SaveChangesAsync();

        var analysis = Analysis(116.7) with { Bpm = new BpmEstimate(116.7, 0.5f, Faster: 175) };
        await TrackAnalysisStore.SaveAsync(db.Context, db.LilSouljah.Id, analysis, NullLogger.Instance);

        Assert.Equal(175, (await Reload(db.LilSouljah.Id)).Bpm);
    }

    [Fact]
    public async Task Store_NoTagsNearby_KeepsTheEstimate()
    {
        var db = TestDatabase;

        await TrackAnalysisStore.SaveAsync(db.Context, db.LilSouljah.Id, Analysis(95.5), NullLogger.Instance);

        Assert.Equal(95.5, (await Reload(db.LilSouljah.Id)).Bpm);
    }

    private static TrackAnalysis ValenceEnergyAnalysis(float valence, float energy) =>
        new([], null, null, null, new ValenceEnergy(valence, energy));

    [Fact]
    public async Task Store_SavesValenceAndEnergy_OnATrackWithNone()
    {
        var db = TestDatabase;

        await TrackAnalysisStore.SaveAsync(db.Context, db.LilSouljah.Id, ValenceEnergyAnalysis(6.4f, 3.1f),
            NullLogger.Instance);

        var saved = await Reload(db.LilSouljah.Id);
        Assert.Equal(6.4f, saved.Valence);
        Assert.Equal(3.1f, saved.Energy);
    }

    [Fact]
    public async Task Store_KeepsImportedValenceAndEnergy()
    {
        var db = TestDatabase;
        var track = db.LilSouljah;
        track.Valence = 2.5f;
        track.Energy = 7.5f;
        await db.Context.SaveChangesAsync();

        // A later analysis (a scan or Analyse again) has its own values
        await TrackAnalysisStore.SaveAsync(db.Context, track.Id, ValenceEnergyAnalysis(6.4f, 3.1f), NullLogger.Instance);

        var saved = await Reload(track.Id);
        Assert.Equal(2.5f, saved.Valence);
        Assert.Equal(7.5f, saved.Energy);
    }

    [Fact]
    public async Task Store_AnalysisWithoutValenceEnergy_KeepsThem()
    {
        var db = TestDatabase;
        var track = db.LilSouljah;
        track.Valence = 2.5f;
        track.Energy = 7.5f;
        await db.Context.SaveChangesAsync();

        await TrackAnalysisStore.SaveAsync(db.Context, track.Id, Analysis(120), NullLogger.Instance);

        var saved = await Reload(track.Id);
        Assert.Equal(2.5f, saved.Valence);
        Assert.Equal(7.5f, saved.Energy);
        Assert.Equal(0.6f, saved.MoodAggressive);
    }
}
