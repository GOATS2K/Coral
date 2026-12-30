using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

public class LibraryPageTests
{
    private static SimpleArtistDto Artist(string name, Guid? id = null) => new() { Id = id ?? Guid.NewGuid(), Name = name, Favorited = false };

    private static SimpleAlbumDto Album(string name, int year, AlbumType? type = AlbumType.Album, DateTimeOffset? added = null, params SimpleArtistDto[] artists) => new()
    {
        Id = Guid.NewGuid(), Name = name, ReleaseYear = year, Type = type, CreatedAt = added ?? DateTimeOffset.UnixEpoch,
        Favorited = false, Artists = artists.Length > 0 ? artists : [Artist("Someone")],
    };

    [Fact]
    public void RecentlyPlayedGroupsByDayWeekAndMonth()
    {
        var now = new DateTime(2026, 12, 4, 15, 0, 0); // a Friday
        Assert.Equal("Today", RecentlyPlayedPageViewModel.Group(now.AddHours(-3), now));
        Assert.Equal("Yesterday", RecentlyPlayedPageViewModel.Group(new DateTime(2026, 12, 3, 23, 0, 0), now));
        Assert.Equal("Earlier this week", RecentlyPlayedPageViewModel.Group(new DateTime(2026, 11, 30, 9, 0, 0), now)); // Monday
        Assert.Equal("Earlier this month", RecentlyPlayedPageViewModel.Group(new DateTime(2026, 12, 1, 9, 0, 0), new DateTime(2026, 12, 10)));
        Assert.Equal("November", RecentlyPlayedPageViewModel.Group(new DateTime(2026, 11, 29, 9, 0, 0), now)); // Sunday before
        Assert.Equal("November 2025", RecentlyPlayedPageViewModel.Group(new DateTime(2025, 11, 2), now));
    }

    [Fact]
    public void ArtistCellsSayTheServersReleaseCount()
    {
        Assert.Equal("1 release", new ArtistCellViewModel("A", 1, () => { }).Albums);
        Assert.Equal("3 releases", new ArtistCellViewModel("A", 3, () => { }).Albums);
        Assert.True(new ArtistCellViewModel("A", 3, () => { }).HasAlbums);
        Assert.False(new ArtistCellViewModel("C", null, () => { }).HasAlbums); // a server older than 5e43ad8
    }

    [Fact]
    public void MostReleasesSortsByCountThenName()
    {
        ArtistCellViewModel[] cells = [new("beta", 2, () => { }), new("Alpha", 2, () => { }), new("Zed", 9, () => { }), new("Moby", 1, () => { })];
        Assert.Equal(["Zed", "Alpha", "beta", "Moby"], ArtistsPageViewModel.Sorted(cells, "Most releases").Select(c => c.Name));
        Assert.Equal(["Alpha", "beta", "Moby", "Zed"], ArtistsPageViewModel.Sorted(cells, "Name").Select(c => c.Name));
    }

    [Fact]
    public void AlbumSortOrders()
    {
        var albums = new[]
        {
            Album("beta", 2019, added: DateTimeOffset.UnixEpoch.AddDays(3), artists: [Artist("Zed")]),
            Album("Alpha", 2021, added: DateTimeOffset.UnixEpoch.AddDays(1), artists: [Artist("Abba")]),
            Album("Gamma", 2020, added: DateTimeOffset.UnixEpoch.AddDays(2), artists: [Artist("Moby")]),
        };
        Assert.Equal(["beta", "Gamma", "Alpha"], AlbumsPageViewModel.Sorted(albums, "Recently added").Select(x => x.Name));
        Assert.Equal(["Alpha", "beta", "Gamma"], AlbumsPageViewModel.Sorted(albums, "Title").Select(x => x.Name));
        Assert.Equal(["Alpha", "Gamma", "beta"], AlbumsPageViewModel.Sorted(albums, "Artist").Select(x => x.Name));
        Assert.Equal(["Alpha", "Gamma", "beta"], AlbumsPageViewModel.Sorted(albums, "Year").Select(x => x.Name));

        // Gamma and Alpha changed in the same second: by title
        var changed = DateTimeOffset.UnixEpoch.AddDays(9);
        SimpleAlbumDto[] modified = [albums[0] with { ModifiedAt = changed.AddDays(-5) }, albums[2] with { ModifiedAt = changed.AddMilliseconds(500) }, albums[1] with { ModifiedAt = changed }];
        Assert.Equal(["Alpha", "Gamma", "beta"], AlbumsPageViewModel.Sorted(modified, "Recently modified").Select(x => x.Name));
    }

    [Fact]
    public void ReleasesByYear_TheFullDateDecidesWithinAYear()
    {
        SimpleAlbumDto Dated(string name, int year, string? date) => Album(name, year) with { ReleaseDate = date };
        var albums = new[]
        {
            Dated("Year only", 2021, "2021"), Dated("Older", 2019, "2019-03-02"), Dated("May", 2021, "2021-05"),
            Dated("Late", 2021, "2021-11-30"), Dated("Early", 2021, "2021-01-15"), Dated("Also year only", 2021, "2021"),
            // A date that can't exist: no ReleaseYear, the year in ReleaseDate
            Dated("Impossible", 0, "2020"),
        };

        Assert.Equal(["Late", "Early", "May", "Also year only", "Year only", "Impossible", "Older"],
            AlbumsPageViewModel.Sorted(albums, "Year").Select(x => x.Name));
        Assert.Equal(["Late", "Early", "May", "Also year only", "Year only", "Impossible", "Older"],
            Discography.Newest(albums).Select(x => x.Name));
        Assert.Equal(["Older", "Impossible", "Early", "Late", "May", "Also year only", "Year only"],
            albums.OldestFirst().ThenBy(a => a.Name).Select(x => x.Name));
    }

    [Fact]
    public void DiscographySplitsKindsAndDropsDuplicatesAndEmptySections()
    {
        var lp = Album("LP", 2018);
        var ep = Album("EP", 2019, AlbumType.EP);
        var single = Album("Single", 2020, AlbumType.Single);
        var feat = Album("Feat", 2021);
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = [lp, ep, single], FeaturedIn = [feat, lp], RemixerIn = [], InCompilation = [feat],
        };
        var groups = Discography.Groups(artist);
        Assert.Equal(["Albums", "EPs", "Singles", "Featured in"], groups.Select(g => g.Title));
        Assert.Equal([feat.Id], groups[3].Albums.Select(x => x.Id));
        Assert.Equal(["Single", "EP", "LP"], Discography.Newest([lp, ep, single]).Select(x => x.Name));
        Assert.Equal(["LP", "EP", "Single"], Discography.Ordered([lp, ep, single], "Oldest").Select(x => x.Name));
        Assert.Equal(["EP", "LP", "Single"], Discography.Ordered([lp, ep, single], "Title").Select(x => x.Name));
    }

    private static ICoralApi ArtistApi(ArtistDto artist)
    {
        var api = Make.Api();
        api.Artist(artist.Id, Arg.Any<CancellationToken>()).Returns(artist);
        api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        return api;
    }

    private static ShellViewModel Shell(ICoralApi api) =>
        new(new Coral.Desktop.Playback.Player(new FakeEngine(), () => null) { Autoplay = false },
            new Coral.Desktop.Services.SessionStore(Path.Combine(TestTemp.Root, "coral-disc-tests", Guid.NewGuid().ToString("N"))), null) { Api = api };

    private static AlbumDto WithTracks(SimpleAlbumDto a) => new()
    {
        Id = a.Id, Name = a.Name, ReleaseYear = a.ReleaseYear, CreatedAt = a.CreatedAt, Favorited = false, Genres = [], Type = a.Type,
        Artists = a.Artists, Tracks = [Make.Track($"{a.Name} 1", a.Id)],
    };

    [Fact]
    public async Task TheArtistPageFiltersByTypeFromAll()
    {
        var lp = Album("LP", 2018);
        var ep = Album("EP", 2019, AlbumType.EP);
        var comp = Album("Comp", 2020, AlbumType.Compilation, artists: [Artist("Various")]);
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = [lp, ep], FeaturedIn = [], RemixerIn = [], InCompilation = [comp],
        };
        var api = ArtistApi(artist);
        var page = new ArtistPageViewModel(Shell(api), artist.Id, "X");
        await page.EnsureLoaded();

        // The list view first: every release as a block.
        Assert.True(page.ListView);
        Assert.Equal(["All", "Albums", "EPs", "Appears in"], page.Filters.Select(f => f.Title));
        Assert.Equal([true, false, false, false], page.Filters.Select(f => f.IsSelected));
        Assert.Equal(["Albums", "EPs", "Appears in"], page.Releases.Select(x => x.Title));
        Assert.All(page.Releases, x => Assert.True(x.ShowTitle));
        Assert.All(page.Releases, x => Assert.IsType<ReleaseTracksViewModel>(Assert.Single(x.Rows)));

        page.Filters[2].PickCommand.Execute(null); // EPs
        var only = Assert.Single(page.Releases);
        Assert.Equal("EPs", only.Title);
        Assert.False(only.ShowTitle);
        Assert.Equal([false, false, true, false], page.Filters.Select(f => f.IsSelected));

        page.ListView = false; // the grid: covers in rows, the type stays
        page.Resort();
        Assert.IsType<ArtistCardRow>(Assert.Single(Assert.Single(page.Releases).Rows));

        page.Filters[0].PickCommand.Execute(null);
        Assert.Equal(3, page.Releases.Count);
    }

    [Fact]
    public async Task TheGridShowsTwoRowsOfALongTypeAndSeeAllPicksIt()
    {
        var singles = Enumerable.Range(0, 30).Select(i => Album($"Single {i}", 2000 + i, AlbumType.Single)).ToList();
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = [Album("LP", 2018), .. singles], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        };
        var api = ArtistApi(artist);
        var page = new ArtistPageViewModel(Shell(api), artist.Id, "X") { ListView = false };
        await page.EnsureLoaded();
        page.ListView = false;
        page.Resort();

        var section = page.Releases.Single(s => s.Title == "Singles");
        Assert.True(section.HasSeeAll);
        Assert.Equal(2, section.Rows.Count);
        Assert.Equal(page.GridColumns * 2, section.Rows.OfType<ArtistCardRow>().Sum(r => r.Cards.Count));
        // The newest first, the year under the title.
        var first = section.Rows.OfType<ArtistCardRow>().First().Cards[0];
        Assert.Equal("Single 29", first.Title);
        Assert.Equal("2029", first.Subtitle);

        section.SeeAllCommand.Execute(null);
        Assert.True(page.Filters.Single(f => f.Title == "Singles").IsSelected);
        var all = Assert.Single(page.Releases);
        Assert.False(all.HasSeeAll);
        Assert.Equal(30, all.Rows.OfType<ArtistCardRow>().Sum(r => r.Cards.Count));
    }

    [Fact]
    public async Task TheGridFollowsTheContentWidthDownTo420()
    {
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = Enumerable.Range(0, 12).Select(i => Album($"LP {i}", 2000 + i)).ToList(), FeaturedIn = [], RemixerIn = [], InCompilation = [],
        };
        var shell = Shell(ArtistApi(artist));
        shell.ContentWidth = 1200;
        var page = new ArtistPageViewModel(shell, artist.Id, "X");
        shell.Navigate(page);
        await page.EnsureLoaded();
        page.ListView = false;
        Assert.Equal(5, page.GridColumns);
        Assert.All(Assert.Single(page.Releases).Rows.OfType<ArtistCardRow>().SkipLast(1), r => Assert.Equal(5, r.Cards.Count));

        // A bar dragged wider: the content is 420, and one cover fills a row.
        shell.ContentWidth = 420;
        Assert.Equal(1, page.GridColumns);
        Assert.Equal(12, Assert.Single(page.Releases).Rows.Count);
        Assert.Equal(1, ArtistPageViewModel.GridColumnsFor(420));
        Assert.Equal(1, ArtistPageViewModel.GridColumnsFor(447));
        Assert.Equal(2, ArtistPageViewModel.GridColumnsFor(448));
    }

    [Fact]
    public async Task TheListLoadsItsReleasesTwentyAtATime()
    {
        var albums = Enumerable.Range(0, 45).Select(i => Album($"LP {i}", 2000 + i)).ToList();
        var artist = new ArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false, Releases = albums, FeaturedIn = [], RemixerIn = [], InCompilation = [] };
        var newest = albums.AsEnumerable().Reverse().ToList();
        var api = ArtistApi(artist);
        api.Discography(artist.Id, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var data = newest.Skip(c.ArgAt<int>(1)).Take(c.ArgAt<int>(2)).Select(WithTracks).ToList();
            return new AlbumDtoPaginatedQuery { Data = data, TotalRecords = 45, ResultCount = data.Count, AvailableRecords = 0 };
        });
        var page = new ArtistPageViewModel(Shell(api), artist.Id, "X");
        await page.EnsureLoaded();
        var blocks = page.Releases.SelectMany(s => s.Rows.OfType<ReleaseTracksViewModel>()).ToList();
        Assert.Equal(45, blocks.Count);
        // The first page comes with the artist; nothing else loads until a block comes near the window.
        await api.Received(1).Discography(artist.Id, 0, 20, Arg.Any<CancellationToken>());
        await api.DidNotReceive().Discography(artist.Id, 20, 20, Arg.Any<CancellationToken>());

        // The first and the fifth block share one request; the 25th asks for the next page.
        await Task.WhenAll(page.LoadBlock(blocks[0]), page.LoadBlock(blocks[4]), page.LoadBlock(blocks[24]));
        await api.Received(1).Discography(artist.Id, 0, 20, Arg.Any<CancellationToken>());
        await api.Received(1).Discography(artist.Id, 20, 20, Arg.Any<CancellationToken>());
        await api.DidNotReceiveWithAnyArgs().Album(default, default);
        Assert.Single(blocks[24].Rows);
        Assert.Empty(blocks[1].Rows);
    }

    [Fact]
    public async Task AServerWithoutTheDiscographyLoadsEachAlbum()
    {
        var lp = Album("LP", 2018);
        var artist = new ArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false, Releases = [lp], FeaturedIn = [], RemixerIn = [], InCompilation = [] };
        var api = ArtistApi(artist);
        api.Discography(artist.Id, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AlbumDtoPaginatedQuery>(new CoralApiException(new ApiError { Error = "Not found" }, System.Net.HttpStatusCode.NotFound)));
        api.Album(lp.Id, Arg.Any<CancellationToken>()).Returns(WithTracks(lp));
        var page = new ArtistPageViewModel(Shell(api), artist.Id, "X");
        await page.EnsureLoaded();
        var block = page.Releases.SelectMany(s => s.Rows.OfType<ReleaseTracksViewModel>()).Single();
        await page.LoadBlock(block);
        Assert.Single(block.Rows);
    }

    [Fact]
    public async Task AFailedReleaseSaysSoAndTryAgainLoadsIt()
    {
        var lp = Album("LP", 2018);
        var artist = new ArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false, Releases = [lp], FeaturedIn = [], RemixerIn = [], InCompilation = [] };
        var api = ArtistApi(artist);
        var fail = true;
        api.Discography(artist.Id, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => fail
            ? Task.FromException<AlbumDtoPaginatedQuery>(new CoralApiException(new ApiError { Error = "The server answered with an error (500)." }, System.Net.HttpStatusCode.InternalServerError))
            : Task.FromResult(new AlbumDtoPaginatedQuery { Data = [WithTracks(lp)], TotalRecords = 1, ResultCount = 1, AvailableRecords = 0 }));
        api.Album(lp.Id, Arg.Any<CancellationToken>()).Returns(_ => fail
            ? Task.FromException<AlbumDto>(new CoralApiException(new ApiError { Error = "The server answered with an error (500)." }, System.Net.HttpStatusCode.InternalServerError))
            : Task.FromResult(WithTracks(lp)));
        var page = new ArtistPageViewModel(Shell(api), artist.Id, "X");
        await page.EnsureLoaded();
        var block = page.Releases.SelectMany(s => s.Rows.OfType<ReleaseTracksViewModel>()).Single();
        await page.LoadBlock(block);
        Assert.True(block.HasFailed);
        Assert.Equal("The server answered with an error (500).", block.Failed);
        Assert.Empty(block.Rows);

        // The server works again: Try again loads it, with the paged request (one failure keeps the pages on).
        fail = false;
        api.ClearReceivedCalls();
        await block.TryAgainCommand.ExecuteAsync(null);
        Assert.False(block.HasFailed);
        Assert.Single(block.Rows);
        await api.Received(1).Discography(artist.Id, 0, 20, Arg.Any<CancellationToken>());
        await api.DidNotReceiveWithAnyArgs().Album(default, default);
    }

    [Fact]
    public async Task PlayLoadsTheTracksItself_AndAnArtistWithNoOwnReleasesPlaysThePage()
    {
        var feat = Album("Feat", 2021);
        var comp = Album("Comp", 2020, AlbumType.Compilation, artists: [Artist("Various")]);
        var artist = new ArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false, Releases = [], FeaturedIn = [feat], RemixerIn = [], InCompilation = [comp] };
        var api = ArtistApi(artist);
        api.Album(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(c => WithTracks(c.ArgAt<Guid>(0) == feat.Id ? feat : comp));
        var shell = Shell(api);
        var page = new ArtistPageViewModel(shell, artist.Id, "X");
        await page.EnsureLoaded();

        await page.PlayCommand.ExecuteAsync(null);
        Assert.Equal(["Feat 1", "Comp 1"], shell.Player.Queue.Select(q => q.Track.Title));

        // A release's Play before its tracks came: it loads them and plays.
        var block = page.Releases.SelectMany(s => s.Rows.OfType<ReleaseTracksViewModel>()).Single(b => b.Id == comp.Id);
        Assert.Empty(block.Rows);
        await block.PlayCommand.ExecuteAsync(null);
        Assert.Equal("Comp 1", shell.Player.Current!.Track.Title);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlayAndShuffleWithAnAlbumThatFailsLeaveTheQueue_AndTheAppStays(bool unreachable)
    {
        var lp = Album("LP", 2018);
        var ep = Album("EP", 2019, AlbumType.EP);
        var artist = new ArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false, Releases = [lp, ep], FeaturedIn = [], RemixerIn = [], InCompilation = [] };
        var api = ArtistApi(artist);
        CoralApiException Error() => unreachable
            ? CoralApiException.UnreachableServer(new HttpRequestException("gone"))
            : new CoralApiException(new ApiError { Error = "Album not found." }, System.Net.HttpStatusCode.NotFound);
        api.Discography(artist.Id, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromException<AlbumDtoPaginatedQuery>(Error()));
        api.Album(lp.Id, Arg.Any<CancellationToken>()).Returns(WithTracks(lp));
        api.Album(ep.Id, Arg.Any<CancellationToken>()).Returns(_ => Task.FromException<AlbumDto>(Error()));
        var shell = Shell(api);
        var page = new ArtistPageViewModel(shell, artist.Id, "X");
        await page.EnsureLoaded();
        var queued = Make.Track("Already queued");
        shell.Play([queued], 0, new Coral.Desktop.Playback.PlaybackContext(Coral.Desktop.Playback.PlaybackContextKind.Tracks, Guid.Empty));

        // The header's buttons, and a release's: nothing escapes to the window's thread, and the queue stays.
        await page.PlayCommand.ExecuteAsync(null);
        await page.ShufflePlayCommand.ExecuteAsync(null);
        var block = page.Releases.SelectMany(x => x.Rows.OfType<ReleaseTracksViewModel>()).Single(b => b.Id == ep.Id);
        await block.PlayCommand.ExecuteAsync(null);
        await block.ShufflePlayCommand.ExecuteAsync(null);
        Assert.Equal([queued.Id], shell.Player.Queue.Select(q => q.Track.Id));
        Assert.True(block.HasFailed);
        // An unreachable server shows the offline card, as on the Tracks page.
        Assert.Equal(unreachable, shell.Offline);
    }

    [Fact]
    public void TheArtistPageHasNoPillsUnderTwoTypes()
    {
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = [Album("A", 2018), Album("B", 2019)], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        };
        Assert.Single(Discography.Groups(artist));
    }
}
