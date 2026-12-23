using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The user (task 466): the Tracks page pages on the server in Coral.Web's order, and Shuffle plays the whole library
/// in a new order every time, with no repeats, and with no tracks over 20 minutes or hidden tracks.
/// </summary>
public class TrackListingTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly TrackListCache _cache = new();

    /// <summary>Each call a new service (as each request), sharing the server's one cache.</summary>
    private LibraryService Library() => new(TestDatabase.Context, new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(), Substitute.For<IEmbeddingService>(),
        new ArtworkMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context), _cache);

    private async Task OnlyTheseTracks()
    {
        await TestDatabase.Context.Tracks.ExecuteDeleteAsync();
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private Track Add(string title, string album = "Album", string artist = "Artist", int seconds = 200)
    {
        var track = new Track
        {
            Title = title,
            DurationInSeconds = seconds,
            Album = new Album { Name = album, Artists = [] },
            Artists = [new ArtistWithRole { Role = ArtistRole.Main, Artist = new Artist { Name = artist } }],
            AudioFile = new AudioFile
            {
                FilePath = "",
                AudioMetadata = new AudioMetadata { Codec = "FLAC", Channels = 2, Bitrate = 1411, SampleRate = 44100 },
                Library = new MusicLibrary { LibraryPath = "" },
            },
        };
        TestDatabase.Context.Tracks.Add(track);
        return track;
    }

    private async Task Save()
    {
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private async Task<List<Guid>> ShuffleAll(Guid seed, string? find = null, int limit = 3)
    {
        var ids = new List<Guid>();
        Guid? after = null;
        while (true)
        {
            var page = await Library().GetShuffle(seed, after, find, limit);
            Assert.Equal(seed, page.Seed);
            if (page.Tracks.Count == 0) return ids;
            ids.AddRange(page.Tracks.Select(t => t.Id));
            after = page.Tracks[^1].Id;
        }
    }

    // The order of these titles from Coral.Web's sort: a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true }).
    private static readonly string[] WebOrder =
    [
        "_Intro", "(Live)", "9 Lives", "10 Seconds", "ångström", "Apple", "Bär", "bas", "Éclair", "eclair b", "Ölfass",
        "Track 1", "track 2", "Track 10", "über", "Zebra",
    ];

    [Fact]
    public async Task Page_SortsAsTheWebDoes()
    {
        await OnlyTheseTracks();
        foreach (var title in WebOrder.Reverse()) Add(title);
        await Save();

        var page = await Library().GetTrackPage(TrackSort.Title, null, 0, 200);

        Assert.Equal(WebOrder, page.Tracks.Select(t => t.Title));
        Assert.Equal(WebOrder.Length, page.Total);
    }

    [Fact]
    public async Task Page_SortsByArtistAndAlbum_TiesByTitle()
    {
        await OnlyTheseTracks();
        Add("b", album: "Zulu", artist: "Ärzte");
        Add("a", album: "Zulu", artist: "arzte");
        Add("c", album: "alpha", artist: "Bob");
        await Save();

        var byArtist = await Library().GetTrackPage(TrackSort.Artist, null, 0, 200);
        var byAlbum = await Library().GetTrackPage(TrackSort.Album, null, 0, 200);

        Assert.Equal(["a", "b", "c"], byArtist.Tracks.Select(t => t.Title));
        Assert.Equal(["c", "a", "b"], byAlbum.Tracks.Select(t => t.Title));
    }

    [Fact]
    public async Task Page_OffsetLimitAndFind()
    {
        await OnlyTheseTracks();
        foreach (var title in WebOrder) Add(title);
        Add("Something", album: "Crème Brûlée");
        Add("Other", artist: "Björk");
        await Save();

        var second = await Library().GetTrackPage(TrackSort.Title, null, 3, 2);
        Assert.Equal(["10 Seconds", "ångström"], second.Tracks.Select(t => t.Title));
        Assert.Equal(WebOrder.Length + 2, second.Total);

        // Case and accents ignored, in the title, album or artist.
        var found = await Library().GetTrackPage(TrackSort.Title, "ECLAIR", 0, 200);
        Assert.Equal(["Éclair", "eclair b"], found.Tracks.Select(t => t.Title));
        Assert.Equal(2, found.Total);
        Assert.Equal(["Something"], (await Library().GetTrackPage(TrackSort.Title, "creme", 0, 200)).Tracks.Select(t => t.Title));
        Assert.Equal(["Other"], (await Library().GetTrackPage(TrackSort.Title, "bjork", 0, 200)).Tracks.Select(t => t.Title));
    }

    [Fact]
    public async Task Shuffle_PlaysEveryTrackOnce_LeavesOutLongAndHiddenTracks()
    {
        var db = TestDatabase;
        var me = db.SignIn("me");
        var other = db.SignIn("other");
        await OnlyTheseTracks();
        var tracks = Enumerable.Range(0, 20).Select(i => Add($"Track {i}", seconds: 1200)).ToList();
        var mix = Add("Mix", seconds: 1201);
        var mine = Add("Hidden by me");
        var theirs = Add("Hidden by other");
        await Save();
        db.Context.ExcludedTracks.Add(new ExcludedTrack { TrackId = mine.Id, UserId = me });
        db.Context.ExcludedTracks.Add(new ExcludedTrack { TrackId = theirs.Id, UserId = other });
        await Save();
        db.Context.CurrentUserId = me;

        var played = await ShuffleAll(Guid.NewGuid());

        Assert.Equal(played.Count, played.Distinct().Count());
        Assert.Equal(tracks.Select(t => t.Id).Append(theirs.Id).Order(), played.Order());
        Assert.DoesNotContain(mix.Id, played);
        Assert.DoesNotContain(mine.Id, played);
    }

    [Fact]
    public async Task Shuffle_SeedsGiveOrders_SameSeedSameOrder()
    {
        await OnlyTheseTracks();
        for (var i = 0; i < 30; i++) Add($"Track {i}");
        await Save();
        var seed = Guid.NewGuid();

        var first = await ShuffleAll(seed);
        var again = await ShuffleAll(seed, limit: 7);
        var other = await ShuffleAll(Guid.NewGuid());

        Assert.Equal(first, again);
        Assert.NotEqual(first, other);
        Assert.Equal(first.Order(), other.Order());
        // Not the list's own order.
        var listed = (await Library().GetTrackPage(TrackSort.Title, null, 0, 200)).Tracks.Select(t => t.Id);
        Assert.NotEqual(listed, first);
    }

    [Fact]
    public async Task Shuffle_NoSeed_StartsANewOrder()
    {
        await OnlyTheseTracks();
        for (var i = 0; i < 30; i++) Add($"Track {i}");
        await Save();

        var a = await Library().GetShuffle(null, null, null, 30);
        var b = await Library().GetShuffle(null, null, null, 30);

        Assert.NotEqual(a.Seed, b.Seed);
        Assert.NotEqual(a.Tracks.Select(t => t.Id), b.Tracks.Select(t => t.Id));
    }

    [Fact]
    public async Task Shuffle_TrackAddedLater_StillPlays_DeletedCursorStillPages()
    {
        await OnlyTheseTracks();
        for (var i = 0; i < 10; i++) Add($"Track {i}");
        await Save();
        var seed = Guid.NewGuid();
        var start = await Library().GetShuffle(seed, null, null, 3);
        var cursor = start.Tracks[^1].Id;

        await TestDatabase.Context.Tracks.Where(t => t.Id == cursor).ExecuteDeleteAsync();
        // A track added during the run, with an id that lands after the cursor in this seed's order.
        var cursorKey = ShuffleOrder.Key(seed, cursor);
        var addedId = Guid.NewGuid();
        while (ShuffleOrder.Key(seed, addedId) <= cursorKey) addedId = Guid.NewGuid();
        Add("Added later").Id = addedId;
        await Save();
        var rest = new List<Guid>();
        Guid? after = cursor;
        while ((await Library().GetShuffle(seed, after, null, 3)) is { Tracks.Count: > 0 } page)
        {
            rest.AddRange(page.Tracks.Select(t => t.Id));
            after = page.Tracks[^1].Id;
        }

        Assert.Contains(addedId, rest);
        Assert.Equal(8, rest.Count);
        Assert.Empty(rest.Intersect(start.Tracks.Select(t => t.Id)));
    }

    [Fact]
    public async Task Shuffle_WithFind_PlaysExactlyTheMatches_LongAndHiddenIncluded()
    {
        var db = TestDatabase;
        var me = db.SignIn("me");
        await OnlyTheseTracks();
        var a = Add("Deep mix", seconds: 3600);
        var b = Add("deep cut");
        var c = Add("Shallow", album: "Deep Album");
        Add("Something else");
        await Save();
        db.Context.ExcludedTracks.Add(new ExcludedTrack { TrackId = b.Id, UserId = me });
        await Save();
        db.Context.CurrentUserId = me;

        var played = await ShuffleAll(Guid.NewGuid(), find: "DEEP", limit: 2);
        var shown = (await Library().GetTrackPage(TrackSort.Title, "DEEP", 0, 200)).Tracks.Select(t => t.Id);

        Assert.Equal(new[] { a.Id, b.Id, c.Id }.Order(), played.Order());
        Assert.Equal(shown.Order(), played.Order());
    }

    [Fact]
    public async Task Page_KeptInMemory_ChangesWithTheLibrary()
    {
        await OnlyTheseTracks();
        var a = Add("Alpha", artist: "Zed");
        var b = Add("Beta", artist: "Moby");
        await Save();
        Assert.Equal(["Alpha", "Beta"], (await Library().GetTrackPage(TrackSort.Title, null, 0, 200)).Tracks.Select(t => t.Title));
        Assert.Equal(["Beta", "Alpha"], (await Library().GetTrackPage(TrackSort.Artist, null, 0, 200)).Tracks.Select(t => t.Title));

        // A rename by ExecuteUpdate (no SaveChanges), an artist renamed, a track added and one deleted.
        await TestDatabase.Context.Tracks.Where(t => t.Id == a.Id).ExecuteUpdateAsync(u => u.SetProperty(t => t.Title, "Omega"));
        await TestDatabase.Context.Artists.Where(x => x.Name == "Zed").ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, "Abba"));
        Assert.Equal(["Beta", "Omega"], (await Library().GetTrackPage(TrackSort.Title, null, 0, 200)).Tracks.Select(t => t.Title));
        Assert.Equal(["Omega", "Beta"], (await Library().GetTrackPage(TrackSort.Artist, null, 0, 200)).Tracks.Select(t => t.Title));

        Add("Gamma");
        await Save();
        await TestDatabase.Context.Tracks.Where(t => t.Id == b.Id).ExecuteDeleteAsync();
        var page = await Library().GetTrackPage(TrackSort.Title, null, 0, 200);
        Assert.Equal(["Gamma", "Omega"], page.Tracks.Select(t => t.Title));
        Assert.Equal(2, page.Total);
    }
}
