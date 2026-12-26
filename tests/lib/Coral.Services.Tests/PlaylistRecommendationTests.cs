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
        new AlbumMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context));

    /// <summary>A fixed vector near a shared base (cosine distance about 0.04 to the base), or far from it.</summary>
    /// <remarks>A <paramref name="width"/> of 2 puts it about 0.13 from the base: still within 0.2 of the others.</remarks>
    private static float[] Vector(int seed, bool far = false, double width = 1)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, 1280)
            .Select(i => far ? (float)(random.NextDouble() * 2 - 1) : 1f + (float)((random.NextDouble() - 0.5) * width))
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

        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context), new PlaylistRecommender(Library(), _embeddings));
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
    public async Task GetRecommendations_TheOutlierSeedsEachTime_ItsNeighbourShows()
    {
        // 24 tracks near each other, and one entry far from them with one track near it alone
        var db = TestDatabase;
        var userId = db.SignIn();
        var artist = db.Tatora;
        var near = new List<Track>();
        for (var i = 0; i < 24; i++)
        {
            near.Add(await AddRelease($"Near LP {i}", $"Near {i}", artist));
            await _embeddings.InsertEmbeddingAsync(near[i].Id, Vector(i));
        }

        var outlier = await AddRelease("Far LP", "Far", artist);
        var farVector = Vector(500, far: true);
        await _embeddings.InsertEmbeddingAsync(outlier.Id, farVector);
        var onlyNearOutlier = await AddRelease("Far LP 2", "Far Friend", artist);
        await _embeddings.InsertEmbeddingAsync(onlyNearOutlier.Id, farVector.Select((v, i) => v + (i % 2 == 0 ? 0.02f : -0.02f)).ToArray());

        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context), new PlaylistRecommender(Library(), _embeddings));
        var playlist = (await playlists.CreatePlaylist(userId,
            new CreatePlaylistRequest("Long", null, near.Take(22).Select(t => t.Id).Append(outlier.Id).ToList()))).Playlist!;

        var lists = new List<List<Guid>>();
        for (var seed = 0; seed < 5; seed++)
            lists.Add((await playlists.GetRecommendations(userId, playlist.Id, seed))!.Select(t => t.Id).ToList());

        // The outlier is in the edge band, which always gets seeds, so its neighbour is in every list
        Assert.All(lists, list => Assert.Contains(onlyNearOutlier.Id, list));
        Assert.All(lists, list => Assert.DoesNotContain(outlier.Id, list));
    }

    [Fact]
    public async Task GetRecommendations_AHigherLimit_GivesTheSameFiftyThenTheRest()
    {
        var db = TestDatabase;
        var userId = db.SignIn();
        var tracks = new List<Track>();
        for (var i = 0; i < 80; i++)
        {
            tracks.Add(await AddRelease($"Near LP {i}", $"Near {i}", db.Tatora));
            await _embeddings.InsertEmbeddingAsync(tracks[i].Id, Vector(i));
        }
        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context), new PlaylistRecommender(Library(), _embeddings));
        var playlist = (await playlists.CreatePlaylist(userId,
            new CreatePlaylistRequest("Set", null, tracks.Take(10).Select(t => t.Id).ToList()))).Playlist!;

        var few = (await playlists.GetRecommendations(userId, playlist.Id, seed: 3))!.Select(t => t.Id).ToList();
        var all = (await playlists.GetRecommendations(userId, playlist.Id, seed: 3, limit: 1000))!.Select(t => t.Id).ToList();

        Assert.Equal(50, few.Count);
        Assert.True(all.Count > 50, $"{all.Count} tracks");
        Assert.Equal(few, all.Take(50));
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public async Task GetRecommendations_NothingFartherThanThePlaylistsFarthestTrack()
    {
        // A tight playlist; one library track near it (within 0.2 of its tracks) but farther from its centre than any
        // of them
        var db = TestDatabase;
        var userId = db.SignIn();
        var artist = db.Tatora;
        var tracks = new List<Track>();
        for (var i = 0; i < 12; i++)
        {
            tracks.Add(await AddRelease($"Tight LP {i}", $"Tight {i}", artist));
            await _embeddings.InsertEmbeddingAsync(tracks[i].Id, Vector(i));
        }

        var wide = await AddRelease("Wide LP", "Wide", artist);
        await _embeddings.InsertEmbeddingAsync(wide.Id, Vector(77, width: 2));
        Assert.Contains(wide.Id, (await _embeddings.GetSimilarTracksAsync(tracks[0].Id)).Select(t => t.TrackId));

        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context), new PlaylistRecommender(Library(), _embeddings));
        var playlist = (await playlists.CreatePlaylist(userId,
            new CreatePlaylistRequest("Tight", null, tracks.Take(8).Select(t => t.Id).ToList()))).Playlist!;

        var ids = (await playlists.GetRecommendations(userId, playlist.Id, seed: 3))!.Select(t => t.Id).ToList();

        Assert.Equal(tracks.Skip(8).Select(t => t.Id).ToHashSet(), ids.ToHashSet());
        Assert.DoesNotContain(wide.Id, ids);
    }

    [Fact]
    public async Task SearchFromVectorsAsync_SameAsByIdAndCentreDistancesOfNearTracks()
    {
        var ids = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToList();
        for (var i = 0; i < ids.Count; i++)
            await _embeddings.InsertEmbeddingAsync(ids[i], Vector(i));
        var far = Guid.NewGuid();
        await _embeddings.InsertEmbeddingAsync(far, Vector(50, far: true));
        var seeds = ids.Take(2).ToDictionary(id => id, id => Vector(ids.IndexOf(id)));
        var centre = PlaylistSpread.Centre(seeds.Values.ToList());

        var search = await _embeddings.SearchFromVectorsAsync(seeds, centre, limit: 5, maxDistance: 0.2);
        var byId = await _embeddings.GetSimilarTracksForTracksAsync(seeds.Keys.ToList(), limit: 5, maxDistance: 0.2);
        var expected = await _embeddings.GetDistancesAsync(centre, ids);

        foreach (var seed in seeds.Keys)
            Assert.Equal(byId[seed], search.BySeed[seed]);
        Assert.Equal(ids.ToHashSet(), search.FromCentre.Keys.ToHashSet());   // the far track is near no seed
        foreach (var id in ids)
            Assert.Equal(expected[id], search.FromCentre[id], 5);
    }

    [Fact]
    public async Task GetDistancesAsync_CosineToThePoint_OnlyTheGivenTracks()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        await _embeddings.InsertEmbeddingAsync(a, Vector(1));
        await _embeddings.InsertEmbeddingAsync(b, Vector(2, far: true));
        await _embeddings.InsertEmbeddingAsync(c, Vector(3));
        var point = Vector(1);

        var distances = await _embeddings.GetDistancesAsync(point, [a, b, Guid.NewGuid()]);
        var vectors = await _embeddings.GetEmbeddingsAsync([a, b, Guid.NewGuid()]);

        Assert.Equal(new[] { a, b }.ToHashSet(), distances.Keys.ToHashSet());
        Assert.Equal(0, distances[a], 5);
        Assert.Equal(PlaylistSpread.CosineDistance(point, Vector(2, far: true)), distances[b], 5);
        Assert.Equal(new[] { a, b }.ToHashSet(), vectors.Keys.ToHashSet());
        Assert.Equal(Vector(1), vectors[a]);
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
