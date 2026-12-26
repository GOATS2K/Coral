using Coral.Database.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Tests.Helpers;
using Coral.TestProviders;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using static Coral.Services.ListeningSignal;

namespace Coral.Services.Tests;

/// <summary>
/// The user (task 399): listened time on recommended tracks replaces Like and Dislike. Under 30 s is a skip, a play
/// that counts is a like. A skipped track moves down, tracks close to a liked one move up a little, and both fade.
/// </summary>
public class ListeningSignalTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private static readonly DateTime Now = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

    private static SignalPlay Play(int listened, int duration = 200, double hoursAgo = 1, Guid? track = null) =>
        new(track ?? Guid.NewGuid(), listened, duration, Now.AddHours(-hoursAgo));

    // Classify

    [Theory]
    [InlineData(0, 200, PlayVerdict.Neutral)] // nothing was heard: the player couldn't play it
    [InlineData(1, 200, PlayVerdict.Skipped)]
    [InlineData(29, 200, PlayVerdict.Skipped)]
    [InlineData(30, 200, PlayVerdict.Neutral)]
    [InlineData(99, 200, PlayVerdict.Neutral)]
    [InlineData(100, 200, PlayVerdict.Liked)] // half the track
    [InlineData(240, 600, PlayVerdict.Liked)] // 4 minutes of a long track
    [InlineData(20, 40, PlayVerdict.Liked)] // a short track counts before 30 s
    public void Classify_ByListenedTime(int listened, int duration, PlayVerdict expected)
    {
        Assert.Equal(expected, Classify(Play(listened, duration), Now));
    }

    [Fact]
    public void Classify_APlayStillGoing_IsNoSkip()
    {
        // Started 10 s ago, 200 s long: its app reported 8 s so far
        Assert.Equal(PlayVerdict.Neutral, Classify(Play(8, 200, hoursAgo: 10.0 / 3600), Now));
        Assert.Equal(PlayVerdict.Skipped, Classify(Play(8, 200, hoursAgo: 201.0 / 3600), Now));
    }

    // Weights

    [Fact]
    public void Weight_HalvesEveryHalfLife()
    {
        Assert.Equal(1, Weight(Now, Now), 6);
        Assert.Equal(0.5, Weight(Now.AddDays(-HalfLifeDays), Now), 6);
        Assert.Equal(0.25, Weight(Now.AddDays(-2 * HalfLifeDays), Now), 6);
        Assert.Equal(1, Weight(Now.AddDays(1), Now), 6);
    }

    [Fact]
    public void Skips_AddUp_ToTheMost()
    {
        var track = Guid.NewGuid();
        var once = Skips([Play(5, track: track)], Now);
        var five = Skips(Enumerable.Range(0, 5).Select(_ => Play(5, track: track)).ToList(), Now);
        var old = Skips([new SignalPlay(track, 5, 200, Now.AddDays(-HalfLifeDays))], Now);

        Assert.Equal(1, once[track], 2);
        Assert.Equal(MaxSkipWeight, five[track], 6);
        Assert.Equal(0.5, old[track], 2);
    }

    [Fact]
    public void Likes_KeepTheHeaviest()
    {
        var plays = Enumerable.Range(0, MaxLikedTracks + 10)
            .Select(i => Play(150, hoursAgo: 24 * (i + 1)))
            .ToList();

        var likes = Likes(plays, Now);

        Assert.Equal(MaxLikedTracks, likes.Count);
        Assert.Equal(plays.Take(MaxLikedTracks).Select(p => p.TrackId).ToHashSet(), likes.Keys.ToHashSet());
        Assert.All(likes.Values, w => Assert.InRange(w, 0, 1));
    }

    [Fact]
    public void Closeness_FallsToZeroAtTheRadius()
    {
        Assert.Equal(1, Closeness(0, 1), 6);
        Assert.Equal(0.5, Closeness(LikeRadius / 2, 1), 6);
        Assert.Equal(0, Closeness(LikeRadius, 1), 6);
        Assert.Equal(0, Closeness(0.5, 1), 6);
        Assert.Equal(0.25, Closeness(0, 0.25), 6);
    }

    [Fact]
    public void Compute_GivesSkipsAndLikeCloseness()
    {
        var skipped = Guid.NewGuid();
        var liked = Guid.NewGuid();
        var nearLiked = Guid.NewGuid();
        var farAway = Guid.NewGuid();
        var plays = new[] { Play(3, track: skipped), Play(150, track: liked) };
        var embeddings = new Dictionary<Guid, float[]>
        {
            [liked] = [1, 0],
            [nearLiked] = [1, 0.1f],
            [farAway] = [0, 1],
            [skipped] = [0, 1],
        };

        var signal = Compute(plays, Now, [skipped, nearLiked, farAway], embeddings);

        Assert.Equal(1, signal[skipped].Skips, 2);
        Assert.Equal(0, signal[skipped].Liked);
        Assert.InRange(signal[nearLiked].Liked, 0.9, 1);
        Assert.Equal(0, signal[nearLiked].Skips);
        Assert.False(signal.ContainsKey(farAway));
    }

    // In the track ranking

    private static RankCandidate Candidate(double distance) =>
        new(Guid.NewGuid(), distance, Guid.NewGuid(), [Guid.NewGuid()], new TrackFeatures(null, null, null, null, null));

    [Fact]
    public void Rank_MoreSkips_FurtherDown()
    {
        // Steps of one skip's cost: a skip moves a track past the tracks less than one skip behind it
        var step = TrackSkipCost;
        var c = new[] { 0, 0.5, 1.5, 2.5, 3.5 }.Select(x => Candidate(0.10 + x * step)).ToList();
        var ids = c.Select(x => x.TrackId).ToList();

        var once = RecommendationRanker.Rank(Seed, c, signal: new Dictionary<Guid, TrackSignal> { [ids[0]] = new(1, 0) });
        var thrice = RecommendationRanker.Rank(Seed, c, signal: new Dictionary<Guid, TrackSignal> { [ids[0]] = new(3, 0) });

        Assert.Equal(ids, RecommendationRanker.Rank(Seed, c));
        Assert.Equal(1, once.IndexOf(ids[0]));
        Assert.Equal(3, thrice.IndexOf(ids[0]));
    }

    [Fact]
    public void Rank_ALike_MovesNearNeighboursOnly()
    {
        var bonus = TrackLikeBonus;
        var a = Candidate(0.10);
        var b = Candidate(0.10 + bonus);
        var c = Candidate(0.10 + 1.5 * bonus);
        var far = Candidate(0.10 + 3 * bonus);
        var fullLike = new Dictionary<Guid, TrackSignal> { [c.TrackId] = new(0, 1), [far.TrackId] = new(0, 1) };

        var ranked = RecommendationRanker.Rank(Seed, [a, b, c, far], signal: fullLike);

        // c goes before b, which was less than one bonus ahead; far stays behind every track more than a bonus closer
        Assert.Equal([a.TrackId, c.TrackId, b.TrackId, far.TrackId], ranked);
        Assert.True(TrackLikeBonus < RecommendationRanker.SameArtistPenalty);
    }

    private static readonly TrackFeatures Seed = new(null, null, null, null, null);

    // In the playlist scoring

    [Fact]
    public void Score_ASkip_MovesACandidateDown()
    {
        var mood = new MoodFeatures(null, null, null, null, null, null, null);
        var candidates = Enumerable.Range(0, 4)
            .Select(i => new PlaylistCandidate(Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid()], $"song {i}", mood, i))
            .ToList();
        var playlist = new PlaylistProfile([mood]);

        var plain = PlaylistRecommendationScorer.Score(playlist, FeatureSpread.Unit, candidates);
        var skipped = PlaylistRecommendationScorer.Score(playlist, FeatureSpread.Unit, candidates,
            new Dictionary<Guid, TrackSignal> { [candidates[0].TrackId] = new(1, 0) });

        Assert.Equal(candidates[0].TrackId, plain[0].Candidate.TrackId);
        Assert.Equal(candidates[0].TrackId, skipped[^1].Candidate.TrackId);
    }

    // From the plays in the database

    private readonly IEmbeddingService _embeddings = Substitute.For<IEmbeddingService>();

    private LibraryService Library() => new(TestDatabase.Context, new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(), _embeddings,
        new AlbumMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context));

    /// <summary>Believe's neighbours, each from its own album: LilSouljah, GimmeASec, Zusterliefde.</summary>
    private void SimilarToBelieve()
    {
        var db = TestDatabase;
        _embeddings.SimilarTo(db.Believe.Id,
            [(db.Believe.Id, 0.0), (db.LilSouljah.Id, 0.01), (db.GimmeASec.Id, 0.02), (db.Zusterliefde.Id, 0.022)]);
    }

    private async Task<List<Guid>> MoreLikeBelieve() =>
        (await Library().GetRecommendationsForTrack(TestDatabase.Believe.Id)).Select(t => t.Id).ToList();

    private async Task AddPlay(Guid user, Track track, int? listened, Guid? seedTrack = null, Guid? seedPlaylist = null)
    {
        TestDatabase.Context.TrackPlays.Add(new TrackPlay
        {
            UserId = user, TrackId = track.Id, PlayedAt = DateTime.UtcNow.AddHours(-1), ListenedSeconds = listened,
            SeedTrackId = seedTrack, SeedPlaylistId = seedPlaylist,
        });
        await TestDatabase.Context.SaveChangesAsync();
    }

    [Fact]
    public async Task MoreLikeThis_ASkippedTrack_MovesDown()
    {
        var db = TestDatabase;
        var user = db.SignIn();
        SimilarToBelieve();
        var before = await MoreLikeBelieve();
        Assert.Equal([db.LilSouljah.Id, db.GimmeASec.Id, db.Zusterliefde.Id], before);

        // Skipped from another seed: one signal everywhere
        await AddPlay(user, db.LilSouljah, 5, seedTrack: db.BlankPages.Id);

        Assert.Equal([db.GimmeASec.Id, db.Zusterliefde.Id, db.LilSouljah.Id], await MoreLikeBelieve());
    }

    [Fact]
    public async Task MoreLikeThis_TracksNearALikedTrack_MoveUp()
    {
        var db = TestDatabase;
        var user = db.SignIn();
        SimilarToBelieve();
        _embeddings.GetEmbeddingsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(new Dictionary<Guid, float[]>
        {
            [db.BlankPages.Id] = [1, 0],
            [db.Zusterliefde.Id] = [1, 0],
            [db.LilSouljah.Id] = [0, 1],
            [db.GimmeASec.Id] = [0, 1],
        });

        await AddPlay(user, db.BlankPages, 200, seedTrack: db.Fuwarin.Id);

        // Zusterliefde sounds like the liked track: it passes GimmeASec, less than one bonus ahead
        Assert.Equal([db.LilSouljah.Id, db.Zusterliefde.Id, db.GimmeASec.Id], await MoreLikeBelieve());
    }

    [Fact]
    public async Task PlaysWithoutSeedOrTime_OrOfAnotherUser_ChangeNothing()
    {
        var db = TestDatabase;
        var bob = db.SignIn("bob");
        var alice = db.SignIn("alice");
        SimilarToBelieve();

        await AddPlay(alice, db.LilSouljah, 5); // from an album: no seed
        await AddPlay(alice, db.LilSouljah, null, seedTrack: db.Believe.Id); // an older app: no listened time
        await AddPlay(bob, db.LilSouljah, 5, seedTrack: db.Believe.Id); // bob's skip

        Assert.Equal([db.LilSouljah.Id, db.GimmeASec.Id, db.Zusterliefde.Id], await MoreLikeBelieve());
    }
}
