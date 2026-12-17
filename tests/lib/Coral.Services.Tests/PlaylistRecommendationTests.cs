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
/// services.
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
    public async Task GetRecommendations_LeavesOutPlaylistExcludedAndFar_SameSeedSameList()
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

        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context), new PlaylistRecommender(Library()));
        var playlist = (await playlists.CreatePlaylist(userId,
            new CreatePlaylistRequest("Mix", null, [db.Believe.Id, db.LilSouljah.Id]))).Playlist!;
        await new RecommendationExclusionService(db.Context, new FavoritedMappingHelper(db.Context))
            .Add(db.GimmeASec.Id);

        Assert.Contains(db.LilSouljah.Id, (await _embeddings.GetSimilarTracksAsync(db.Believe.Id)).Select(t => t.TrackId));
        Assert.Contains(db.Believe.Id, (await _embeddings.GetSimilarTracksAsync(db.LilSouljah.Id)).Select(t => t.TrackId));
        Assert.DoesNotContain(db.Fuwarin.Id, (await _embeddings.GetSimilarTracksAsync(db.Believe.Id)).Select(t => t.TrackId));

        // act
        var recommendations = await playlists.GetRecommendations(userId, playlist.Id, seed: 7);

        // assert: near tracks only, one per album, as many as there are albums
        var nearOthers = new[] { db.BlankPages, db.Zusterliefde, db.OldTimesSake, db.Starlight, db.Yasukuni, db.Combo, db.DownForWhatever };
        Assert.All(recommendations!, t => Assert.Contains(t.Id, nearOthers.Select(n => n.Id)));
        Assert.Equal(recommendations!.Count, recommendations.Select(t => t.Album.Id).Distinct().Count());
        Assert.Equal(nearOthers.Select(t => t.AlbumId).Distinct().Count(), recommendations.Count);
        Assert.Equal(recommendations.Select(t => t.Id),
            (await playlists.GetRecommendations(userId, playlist.Id, seed: 7))!.Select(t => t.Id));
        var ids = recommendations!.Select(t => t.Id).ToList();
        Assert.DoesNotContain(db.Believe.Id, ids);          // in the playlist
        Assert.DoesNotContain(db.LilSouljah.Id, ids);       // in the playlist
        Assert.DoesNotContain(db.GimmeASec.Id, ids);        // excluded by the user
        Assert.DoesNotContain(believeOnAlbum.Id, ids);      // a playlist song on another release
        Assert.DoesNotContain(db.Fuwarin.Id, ids);          // further than 0.2
    }

    [Fact]
    public async Task GetRecommendations_OlderTracksSeedToo()
    {
        // 24 tracks near each other, and the oldest entry far from them with one track near it alone
        var db = TestDatabase;
        var userId = db.SignIn();
        var artist = db.Tatora;
        var near = new List<Track>();
        for (var i = 0; i < 24; i++)
        {
            near.Add(await AddRelease($"Near LP {i}", $"Near {i}", artist));
            await _embeddings.InsertEmbeddingAsync(near[i].Id, Vector(i));
        }

        var oldest = await AddRelease("Far LP", "Far", artist);
        var farVector = Vector(500, far: true);
        await _embeddings.InsertEmbeddingAsync(oldest.Id, farVector);
        var onlyNearOldest = await AddRelease("Far LP 2", "Far Friend", artist);
        await _embeddings.InsertEmbeddingAsync(onlyNearOldest.Id, farVector.Select((v, i) => v + (i % 2 == 0 ? 0.02f : -0.02f)).ToArray());

        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context), new PlaylistRecommender(Library()));
        // Entries added at the same moment are newest first in playlist order, so the last entry is the oldest
        var playlist = (await playlists.CreatePlaylist(userId,
            new CreatePlaylistRequest("Long", null, near.Take(22).Select(t => t.Id).Append(oldest.Id).ToList()))).Playlist!;

        var lists = new List<List<Guid>>();
        for (var seed = 0; seed < 10; seed++)
            lists.Add((await playlists.GetRecommendations(userId, playlist.Id, seed))!.Select(t => t.Id).ToList());

        // Over 10 draws the oldest entry seeds at least once, and the draws differ
        Assert.Contains(lists, list => list.Contains(onlyNearOldest.Id));
        Assert.True(lists.Select(l => string.Join(",", l)).Distinct().Count() > 1);
        Assert.All(lists, list => Assert.DoesNotContain(oldest.Id, list));
    }

    [Fact]
    public async Task GetFeatureSpread_FromRatedTracksOnly()
    {
        var db = TestDatabase;
        void Rate(Track track, float aggressive, float relaxed, float happy, float valence, float energy)
        {
            track.MoodAggressive = aggressive;
            track.MoodRelaxed = relaxed;
            track.MoodHappy = happy;
            track.Valence = valence;
            track.Energy = energy;
        }

        Rate(db.Believe, 0.2f, 0.5f, 0.1f, 3, 4);
        Rate(db.BlankPages, 0.4f, 0.5f, 0.3f, 5, 4);
        Rate(db.LilSouljah, 0.6f, 0.5f, 0.5f, 7, 7);
        // Only valence: not rated, so it changes nothing
        db.Zusterliefde.Valence = 9;
        await db.Context.SaveChangesAsync();

        var spread = await Library().GetFeatureSpread();

        // Population deviations: of {0.2, 0.4, 0.6} and {0.1, 0.3, 0.5} sqrt(0.08/3), of {3, 5, 7} sqrt(8/3),
        // of {4, 4, 7} sqrt(2), and 0 for relaxed (all 0.5)
        Assert.Equal(Math.Sqrt(0.08 / 3), spread.MoodAggressive, 5);
        Assert.Equal(0, spread.MoodRelaxed, 5);
        Assert.Equal(Math.Sqrt(0.08 / 3), spread.MoodHappy, 5);
        Assert.Equal(Math.Sqrt(8.0 / 3), spread.Valence, 5);
        Assert.Equal(Math.Sqrt(2), spread.Energy, 5);
    }

    [Fact]
    public async Task GetFeatureSpread_NothingRated_Unit()
    {
        TestDatabase.Zusterliefde.Valence = 9;
        await TestDatabase.Context.SaveChangesAsync();

        Assert.Equal(FeatureSpread.Unit, await Library().GetFeatureSpread());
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
