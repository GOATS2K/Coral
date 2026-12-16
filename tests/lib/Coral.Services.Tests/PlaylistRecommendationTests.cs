using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// Playlist recommendations from real embeddings: a DuckDB file with fixed vectors, the real library and playlist
/// services. The expected lists were taken from the code before #300 made the search one batch, and must not change.
/// </summary>
public class PlaylistRecommendationTests(DatabaseFixture fixture) : TransactionTestBase(fixture), IAsyncLifetime
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"coral-embeddings-{Guid.NewGuid():N}.db");
    private EmbeddingService _embeddings = null!;

    async Task IAsyncLifetime.InitializeAsync()
    {
        await InitializeAsync();
        _embeddings = new EmbeddingService(NullLogger<EmbeddingService>.Instance, _databasePath);
        await _embeddings.InitializeAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        _embeddings.Dispose();
        await DisposeAsync();
        foreach (var file in new[] { _databasePath, _databasePath + ".wal" })
            if (File.Exists(file)) File.Delete(file);
    }

    private LibraryService Library() => new(TestDatabase.Context, new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(), _embeddings,
        new ArtworkMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context));

    /// <summary>A fixed vector near a shared base (cosine distance about 0.04 to the base), or far from it.</summary>
    private static float[] Vector(int seed, bool far = false)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, 1280)
            .Select(i => far ? (float)(random.NextDouble() * 2 - 1) : 1f + (float)(random.NextDouble() - 0.5))
            .ToArray();
    }

    private async Task<Track> AddRelease(string albumName, string title, Artist artist)
    {
        var source = TestDatabase.Believe;
        var track = new Track
        {
            Title = title,
            Album = new Album { Name = albumName, CreatedAt = DateTime.UtcNow },
            Artists = [new ArtistWithRole { Artist = artist, Role = ArtistRole.Main }],
            DurationInSeconds = 200,
            CreatedAt = DateTime.UtcNow,
            AudioFile = new AudioFile
            {
                FilePath = "",
                AudioMetadata = source.AudioFile.AudioMetadata,
                Library = source.AudioFile.Library,
            },
        };
        TestDatabase.Context.Tracks.Add(track);
        await TestDatabase.Context.SaveChangesAsync();
        return track;
    }

    [Fact]
    public async Task GetRecommendations_SameListAsBeforeTheBatch()
    {
        // arrange: every track near the others except Fuwarin; Believe and LilSouljah (in the playlist) are
        // within 0.2 of each other, so each is in the other's DuckDB list
        var db = TestDatabase;
        var userId = db.SignIn();
        var believeOnAlbum = await AddRelease("Tatora LP", "believe", db.Tatora);
        var near = new[]
        {
            db.Believe, db.BlankPages, db.LilSouljah, db.Zusterliefde, db.GimmeASec, db.OldTimesSake, db.Starlight,
            db.Yasukuni, db.Combo, db.DownForWhatever, believeOnAlbum,
        };
        for (var i = 0; i < near.Length; i++)
            await _embeddings.InsertEmbeddingAsync(near[i].Id, Vector(i));
        await _embeddings.InsertEmbeddingAsync(db.Fuwarin.Id, Vector(99, far: true));

        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context));
        var playlist = (await playlists.CreatePlaylist(userId,
            new CreatePlaylistRequest("Mix", null, [db.Believe.Id, db.LilSouljah.Id]))).Playlist!;
        await new RecommendationExclusionService(db.Context, new FavoritedMappingHelper(db.Context))
            .Add(db.GimmeASec.Id);

        Assert.Contains(db.LilSouljah.Id, (await _embeddings.GetSimilarTracksAsync(db.Believe.Id)).Select(t => t.TrackId));
        Assert.Contains(db.Believe.Id, (await _embeddings.GetSimilarTracksAsync(db.LilSouljah.Id)).Select(t => t.TrackId));
        Assert.DoesNotContain(db.Fuwarin.Id, (await _embeddings.GetSimilarTracksAsync(db.Believe.Id)).Select(t => t.TrackId));

        // act
        var recommendations = await playlists.GetRecommendations(userId, playlist.Id);

        // assert
        var titles = recommendations!.Select(t => t.Title).ToList();
        Assert.Equal(
        [
            "Starlight (feat. Fox)", "Combo (feat. Satl)", "Blank Pages", "Down For Whatever (Jubei Remix)",
            "Yasukuni", "Old Times' Sake", "Zusterliefde",
        ], titles);
        var ids = recommendations!.Select(t => t.Id).ToList();
        Assert.DoesNotContain(db.Believe.Id, ids);          // in the playlist
        Assert.DoesNotContain(db.LilSouljah.Id, ids);       // in the playlist
        Assert.DoesNotContain(db.GimmeASec.Id, ids);        // excluded by the user
        Assert.DoesNotContain(believeOnAlbum.Id, ids);      // a playlist song on another release
        Assert.DoesNotContain(db.Fuwarin.Id, ids);          // further than 0.2
    }

    [Fact]
    public async Task GetRecommendationsForTracks_EachSeedAsOnItsOwn()
    {
        var db = TestDatabase;
        db.SignIn();
        var tracks = new[]
        {
            db.Believe, db.BlankPages, db.LilSouljah, db.Zusterliefde, db.GimmeASec, db.OldTimesSake, db.Starlight,
            db.Yasukuni, db.Combo, db.DownForWhatever, db.Fuwarin,
        };
        for (var i = 0; i < tracks.Length; i++)
            await _embeddings.InsertEmbeddingAsync(tracks[i].Id, Vector(i, far: i == tracks.Length - 1));
        await new RecommendationExclusionService(db.Context, new FavoritedMappingHelper(db.Context))
            .Add(db.Starlight.Id);
        var seeds = new[] { db.Believe.Id, db.LilSouljah.Id, db.Yasukuni.Id, db.Fuwarin.Id, Guid.NewGuid() };

        var batch = await Library().GetRecommendationsForTracks(seeds);

        Assert.Equal(seeds.ToHashSet(), batch.Keys.ToHashSet());
        foreach (var seed in seeds)
        {
            var alone = await Library().GetRecommendationsForTrack(seed);
            Assert.Equal(alone.Select(t => t.Id), batch[seed].Select(t => t.Id));
            Assert.DoesNotContain(db.Starlight.Id, batch[seed].Select(t => t.Id));
        }
        Assert.NotEmpty(batch[db.Believe.Id]);
        Assert.Empty(batch[db.Fuwarin.Id]);
    }
}
