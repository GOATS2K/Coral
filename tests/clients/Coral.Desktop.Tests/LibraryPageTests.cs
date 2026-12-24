using System.Globalization;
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
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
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
            DiscographyPageViewModel.Newest(albums).Select(x => x.Name));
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
        var groups = DiscographyPageViewModel.Groups(artist);
        Assert.Equal(["Albums", "EPs", "Singles", "Featured in"], groups.Select(g => g.Title));
        Assert.Equal([feat.Id], groups[3].Albums.Select(x => x.Id));
        Assert.Equal(["Single", "EP", "LP"], DiscographyPageViewModel.Newest([lp, ep, single]).Select(x => x.Name));
    }

    [Fact]
    public async Task DiscographyFiltersByTypeFromAll()
    {
        var lp = Album("LP", 2018);
        var ep = Album("EP", 2019, AlbumType.EP);
        var comp = Album("Comp", 2020, AlbumType.Compilation, artists: [Artist("Various")]);
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = [lp, ep], FeaturedIn = [], RemixerIn = [], InCompilation = [comp],
        };
        var api = Make.Api();
        api.Artist(artist.Id, Arg.Any<CancellationToken>()).Returns(artist);
        var shell = new ShellViewModel(new Coral.Desktop.Playback.Player(new FakeEngine(), () => null) { Autoplay = false },
            new Coral.Desktop.Services.SessionStore(Path.Combine(TestTemp.Root, "coral-disc-tests", Guid.NewGuid().ToString("N"))), null) { Api = api };
        var page = new DiscographyPageViewModel(shell, artist.Id, "X");
        await page.EnsureLoaded();

        Assert.True(page.HasFilters);
        Assert.Equal(["All", "Albums", "EPs", "Appears in"], page.Filters.Select(f => f.Title));
        Assert.Equal([true, false, false, false], page.Filters.Select(f => f.IsSelected));
        Assert.Equal(["Albums", "EPs", "Appears in"], page.Sections.Select(x => x.Title));
        Assert.All(page.Sections, x => Assert.True(x.ShowTitle));

        page.Filters[2].PickCommand.Execute(null); // EPs
        var only = Assert.Single(page.Sections);
        Assert.Equal("EPs", only.Title);
        Assert.False(only.ShowTitle);
        Assert.False(only.HasList); // grid view: the list and its 24 below hide
        Assert.Equal([false, false, true, false], page.Filters.Select(f => f.IsSelected));

        page.Filters[2].PickCommand.Execute(null); // the active pill again: nothing
        Assert.Equal("EPs", Assert.Single(page.Sections).Title);

        page.ListView = true; // the switch applies to what's shown
        Assert.Single(Assert.Single(page.Sections).ListRows);
        Assert.True(page.Sections[0].HasList);

        page.Filters[0].PickCommand.Execute(null);
        Assert.Equal(3, page.Sections.Count);

        // A fresh page (opening it again) starts at All.
        var again = new DiscographyPageViewModel(shell, artist.Id, "X");
        await again.EnsureLoaded();
        Assert.Null(again.Filter);
    }

    [Fact]
    public void DiscographyHidesThePillsUnderTwoTypes()
    {
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = [Album("A", 2018), Album("B", 2019)], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        };
        Assert.Single(DiscographyPageViewModel.Groups(artist));
    }

    [Fact]
    public void DiscographySubtitles()
    {
        Assert.Equal("Album · 2019", DiscographyPageViewModel.Subtitle("Albums", Album("A", 2019)));
        Assert.Equal("EP · 2020", DiscographyPageViewModel.Subtitle("EPs", Album("A", 2020, AlbumType.EP)));
        Assert.Equal("Charli Brix · 2023", DiscographyPageViewModel.Subtitle("Featured in", Album("A", 2023, artists: [Artist("Charli Brix")])));
        Assert.Equal("Charli Brix & X · 2023", DiscographyPageViewModel.Subtitle("Featured in", Album("A", 2023, artists: [Artist("Charli Brix"), Artist("X")])));
        Assert.Equal("EP · 2017", DiscographyPageViewModel.Subtitle("EPs", Album("A", 2017, AlbumType.MiniAlbum)));
        Assert.Equal("Compilation · 2017", DiscographyPageViewModel.Subtitle("Appears in", Album("A", 2017, AlbumType.Compilation)));
        Assert.Equal("Someone · 2016", DiscographyPageViewModel.Subtitle("Appears in", Album("A", 2016)));
    }
}
