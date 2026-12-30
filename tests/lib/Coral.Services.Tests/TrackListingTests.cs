using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Tagging;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The user (task 466): the Tracks page pages on the server in Coral.Web's order, and Shuffle plays the whole library
/// in random order, with no tracks over 20 minutes or hidden tracks.
/// </summary>
public class TrackListingTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private LibraryService Library() => new(TestDatabase.Context, new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(), Substitute.For<IEmbeddingService>(),
        new AlbumMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context));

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
    public async Task Ids_AreTheRangeOfThePagesInTheirOrder()
    {
        await OnlyTheseTracks();
        foreach (var title in WebOrder.Reverse()) Add(title);
        await Save();

        var page = await Library().GetTrackPage(TrackSort.Title, null, 0, 200);
        var ids = await Library().GetTrackIds(TrackSort.Title, null, 1, 3);

        Assert.Equal(page.Tracks.Skip(1).Take(3).Select(t => t.Id), ids);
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
    public async Task RecentlyModified_NewestFirst_TiesByTitle_WithFind_AndTheSameWhileAFileWaitsForAScan()
    {
        await OnlyTheseTracks();
        var day = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        Track Modified(string title, string album, int days)
        {
            var track = Add(title, album);
            track.AudioFile.UpdatedAt = day.AddDays(days);
            return track;
        }
        var old = Modified("Old", "", 0);
        Modified("Track 11", "Latest", 2);
        Modified("Track 10", "Later", 2);
        Modified("track 2", "Middle", 1);
        var newest = Modified("Newest", "Old and new", 3);
        old.Album = newest.Album;
        await Save();
        async Task AssertOrder()
        {
            var all = await Library().GetTrackPage(TrackSort.Modified, null, 0, 200);
            Assert.Equal(["Newest", "Track 10", "Track 11", "track 2", "Old"], all.Tracks.Select(t => t.Title));
            var found = await Library().GetTrackPage(TrackSort.Modified, "track", 0, 200);
            Assert.Equal(["Track 10", "Track 11", "track 2"], found.Tracks.Select(t => t.Title));
            // An album goes by its newest file
            var albums = await Library().GetAlbums().Where(a => a.ModifiedAt != null).ToListAsync();
            Assert.Equal(["Old and new", "Middle"], new[] { albums.MaxBy(a => a.ModifiedAt)!.Name, albums.MinBy(a => a.ModifiedAt)!.Name });
            // Home's row has the same dates: the web puts its albums in the Albums list during a scan
            var added = await Library().GetRecentlyAddedAlbums();
            Assert.All(albums, a => Assert.Equal(a.ModifiedAt, added.Single(x => x.Id == a.Id).ModifiedAt));
        }
        await AssertOrder();

        // A tag change has the file read again
        var refresh = new LibraryRefresh(TestDatabase.Context, new ScanChannel(), Substitute.For<ILogger<LibraryRefresh>>());
        await refresh.Refresh([newest.Id], CancellationToken.None, wait: false);
        TestDatabase.Context.ChangeTracker.Clear();

        var stored = await TestDatabase.Context.AudioFiles.Where(f => f.Id == newest.AudioFileId).Select(f => f.UpdatedAt).SingleAsync();
        Assert.NotEqual(day.AddDays(3), stored);   // so the scan reads it
        await AssertOrder();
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

    private async Task<List<Guid>> Shuffle(string? find = null, int limit = 500) =>
        (await Library().GetShuffle(find, limit)).Select(t => t.Id).ToList();

    [Fact]
    public async Task Shuffle_LeavesOutLongAndHiddenTracks_EachOnce()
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

        var played = await Shuffle();

        Assert.Equal(tracks.Select(t => t.Id).Append(theirs.Id).Order(), played.Order());
        Assert.DoesNotContain(mix.Id, played);
        Assert.DoesNotContain(mine.Id, played);
        Assert.Equal(5, (await Shuffle(limit: 5)).Distinct().Count());
    }

    [Fact]
    public async Task Shuffle_GivesAnotherOrderEachTime()
    {
        await OnlyTheseTracks();
        for (var i = 0; i < 30; i++) Add($"Track {i}");
        await Save();

        var a = await Shuffle();
        var b = await Shuffle();

        Assert.Equal(a.Order(), b.Order());
        Assert.NotEqual(a, b);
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

        var played = await Shuffle("DEEP");

        Assert.Equal(new[] { a.Id, b.Id, c.Id }.Order(), played.Order());
        Assert.Equal(2, (await Shuffle("DEEP", limit: 2)).Distinct().Count());
    }
}
