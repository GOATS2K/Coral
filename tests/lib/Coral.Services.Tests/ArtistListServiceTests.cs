using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

public class ArtistListServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private IArtistListService Service => new ArtistListService(TestDatabase.Context, TestDatabase.Mapper);

    /// <summary>Distinct albums over all of each artist's roles, worked out in memory.</summary>
    private async Task<Dictionary<Guid, int>> ExpectedCounts() =>
        (await TestDatabase.Context.ArtistsWithRoles.Include(r => r.Albums).AsNoTracking().ToListAsync())
        .GroupBy(r => r.ArtistId)
        .ToDictionary(g => g.Key, g => g.SelectMany(r => r.Albums).Select(a => a.Id).Distinct().Count());

    /// <summary>Gives an artist with one release a second, newer album, credited as a guest.</summary>
    private record TwoReleases(Guid ArtistId, Album Newer);

    private async Task<TwoReleases> ArtistWithTwoReleases()
    {
        var context = TestDatabase.Context;
        var counts = await ExpectedCounts();
        var artist = await context.Artists.Include(a => a.Roles).FirstAsync(a => a.Roles.Any(r => r.Albums.Any()));
        var guest = artist.Roles.FirstOrDefault(r => r.Role == ArtistRole.Guest);
        if (guest == null)
        {
            guest = new ArtistWithRole { Id = Guid.NewGuid(), ArtistId = artist.Id, Role = ArtistRole.Guest };
            context.ArtistsWithRoles.Add(guest);
        }
        var newer = new Album
        {
            Id = Guid.NewGuid(), Name = "Newer", ReleaseYear = 2999, Artists = [guest], Tracks = [],
        };
        context.Albums.Add(newer);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        Assert.Equal(counts.GetValueOrDefault(artist.Id) + 1, (await ExpectedCounts())[artist.Id]);
        return new TwoReleases(artist.Id, newer);
    }

    [Fact]
    public async Task GetArtists_AllInOnePage_CountsReleasesInEveryRole()
    {
        var twoReleases = (await ArtistWithTwoReleases()).ArtistId;
        var page = await Service.GetArtists(0, 100_000, ArtistSort.Default);

        var expected = await ExpectedCounts();
        Assert.Equal(await TestDatabase.Context.Artists.CountAsync(), page.TotalRecords);
        Assert.Equal(page.TotalRecords, page.Data.Count);
        Assert.Equal(0, page.AvailableRecords);
        Assert.All(page.Data, a => Assert.Equal(expected.GetValueOrDefault(a.Id), a.ReleaseCount));
        Assert.True(page.Data.Single(a => a.Id == twoReleases).ReleaseCount >= 2);
    }

    [Fact]
    public async Task GetArtists_ByReleases_MostFirst_ThenByName_AcrossPages()
    {
        var twoReleases = (await ArtistWithTwoReleases()).ArtistId;
        var first = await Service.GetArtists(0, 3, ArtistSort.Releases);
        var rest = await Service.GetArtists(3, 100_000, ArtistSort.Releases);
        var all = first.Data.Concat(rest.Data).ToList();

        var sorted = all.OrderByDescending(a => a.ReleaseCount).ThenBy(a => a.Name, StringComparer.Ordinal).ToList();
        Assert.Equal(sorted.Select(a => a.Id), all.Select(a => a.Id));
        Assert.Equal(twoReleases, all[0].Id);
        Assert.Equal(3, first.ResultCount);
        Assert.Equal(first.TotalRecords - 3, first.AvailableRecords);
    }

    [Fact]
    public async Task GetArtists_Artwork_IsTheNewestCreditedAlbumsArtwork()
    {
        var context = TestDatabase.Context;
        var (artistId, newest) = await ArtistWithTwoReleases();
        var albums = await context.Albums.Where(al => al.Artists.Any(r => r.ArtistId == artistId)).Select(al => al.Id).ToListAsync();
        await context.Artworks.Where(w => albums.Contains(w.AlbumId)).ExecuteDeleteAsync();
        // The older album's artwork loses to the newer one's
        var older = new Artwork
        {
            Id = Guid.NewGuid(), AlbumId = albums.First(id => id != newest.Id), Colors = ["#ffffff"],
            Paths = [new ArtworkPath { Size = ArtworkSize.Small, Path = "/x/old.jpg", Width = 1, Height = 1 }],
        };
        context.Artworks.Add(older);
        var artwork = new Artwork
        {
            Id = Guid.NewGuid(), AlbumId = newest.Id, Colors = ["#000000"],
            Paths = [new ArtworkPath { Size = ArtworkSize.Small, Path = "/x/small.jpg", Width = 1, Height = 1 }],
        };
        context.Artworks.Add(artwork);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var item = (await Service.GetArtists(0, 100_000, ArtistSort.Default)).Data.Single(a => a.Id == artistId);
        Assert.NotNull(item.Artwork);
        Assert.Contains(artwork.Id.ToString(), item.Artwork!.Small);

        await context.Artworks.Where(w => w.Id == artwork.Id || w.Id == older.Id).ExecuteDeleteAsync();
        item = (await Service.GetArtists(0, 100_000, ArtistSort.Default)).Data.Single(a => a.Id == artistId);
        Assert.Null(item.Artwork);   // none of its albums has artwork
    }

    [Fact]
    public async Task GetArtists_LeaveOutVariousArtists_InEveryOrder_AndFromFavourites()
    {
        var context = TestDatabase.Context;
        var va = new Artist { Id = Guid.NewGuid(), Name = "Various Artists", Roles = [] };
        context.Artists.Add(va);
        context.FavoriteArtists.Add(new FavoriteArtist { Id = Guid.NewGuid(), ArtistId = va.Id });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var listed = await context.Artists.CountAsync() - 1;

        foreach (var sort in Enum.GetValues<ArtistSort>())
        {
            var page = await Service.GetArtists(0, 100_000, sort);
            Assert.DoesNotContain(page.Data, a => a.Id == va.Id);
            Assert.Equal(listed, page.TotalRecords);
        }
        Assert.DoesNotContain(await Service.GetFavoriteArtists(), a => a.Id == va.Id);

        // Startup removes the old favourite, and it can't be favourited again
        Assert.Equal(1, await FavoritesService.RemoveVariousArtistsFavorites(context));
        Assert.False(await context.FavoriteArtists.AnyAsync(f => f.ArtistId == va.Id));
        var favorites = new FavoritesService(context, TestDatabase.Mapper,
            NSubstitute.Substitute.For<Coral.Services.Helpers.IArtworkMappingHelper>(),
            NSubstitute.Substitute.For<IPlaylistService>());
        Assert.Equal(FavoriteResult.NotAllowed, await favorites.AddArtist(va.Id));
        Assert.False(await context.FavoriteArtists.AnyAsync(f => f.ArtistId == va.Id));
        var other = await context.Artists.FirstAsync(a => a.Id != va.Id);
        Assert.Equal(FavoriteResult.Added, await favorites.AddArtist(other.Id));
        Assert.Equal(FavoriteResult.NotFound, await favorites.AddArtist(Guid.NewGuid()));
    }

    [Fact]
    public async Task Favouriting_AnUnknownId_IsNotFound_AndSavesNothing()
    {
        var context = TestDatabase.Context;
        var playlists = new PlaylistService(context, TestDatabase.Mapper);
        var favorites = new FavoritesService(context, TestDatabase.Mapper,
            NSubstitute.Substitute.For<Coral.Services.Helpers.IArtworkMappingHelper>(), playlists);
        var albumFavourites = await context.FavoriteAlbums.CountAsync();
        var likedEntries = await context.PlaylistTracks.CountAsync();

        Assert.Equal(FavoriteResult.NotFound, await favorites.AddTrack(Guid.NewGuid()));
        Assert.Equal(FavoriteResult.NotFound, await favorites.AddAlbum(Guid.NewGuid()));
        Assert.False(await playlists.ReorderTrack(Guid.NewGuid(), 0));
        Assert.Equal(albumFavourites, await context.FavoriteAlbums.CountAsync());
        Assert.Equal(likedEntries, await context.PlaylistTracks.CountAsync());

        // Known ids still work, twice in a row
        var album = await context.Albums.FirstAsync();
        var track = await context.Tracks.FirstAsync();
        Assert.Equal(FavoriteResult.Added, await favorites.AddAlbum(album.Id));
        Assert.Equal(FavoriteResult.Added, await favorites.AddAlbum(album.Id));
        Assert.Equal(FavoriteResult.Added, await favorites.AddTrack(track.Id));
        Assert.Equal(FavoriteResult.Added, await favorites.AddTrack(track.Id));
    }

    [Fact]
    public async Task GetFavoriteArtists_OnlyFavourites_WithTheirCounts()
    {
        var artist = await TestDatabase.Context.Artists.FirstAsync();
        TestDatabase.Context.FavoriteArtists.Add(new FavoriteArtist { Id = Guid.NewGuid(), ArtistId = artist.Id });
        await TestDatabase.Context.SaveChangesAsync();

        var favourites = await Service.GetFavoriteArtists();

        var item = Assert.Single(favourites);
        Assert.Equal(artist.Id, item.Id);
        Assert.True(item.Favorited);
        Assert.Equal((await ExpectedCounts()).GetValueOrDefault(artist.Id), item.ReleaseCount);
    }
}
