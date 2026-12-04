using System.Globalization;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;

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
    public void AlbumCountsCountEachAlbumOncePerArtist()
    {
        var a = Artist("A");
        var b = Artist("B");
        var counts = ArtistsPageViewModel.AlbumCounts([Album("1", 2020, artists: [a, a, b]), Album("2", 2021, artists: [a])]);
        Assert.Equal(2, counts[a.Id]);
        Assert.Equal(1, counts[b.Id]);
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
}
