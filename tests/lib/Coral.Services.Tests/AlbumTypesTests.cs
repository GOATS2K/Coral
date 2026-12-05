using Coral.Database.Models;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

public class AlbumTypesTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private Artist AddArtist(string name)
    {
        var artist = new Artist { Name = name, SearchText = name.ToLowerInvariant(), CreatedAt = DateTime.UtcNow };
        TestDatabase.Context.Artists.Add(artist);
        return artist;
    }

    private Album AddAlbum(string name, AlbumType? type)
    {
        var album = new Album { Name = name, Type = type, Artists = [], SearchText = name, CreatedAt = DateTime.UtcNow };
        TestDatabase.Context.Albums.Add(album);
        return album;
    }

    private void AddTrack(Album album, Artist main, params Artist[] guests)
    {
        TestDatabase.Context.Tracks.Add(new Track
        {
            Title = $"{main.Name} track {Guid.NewGuid():N}",
            Album = album,
            Artists = [
                new ArtistWithRole { Artist = main, Role = ArtistRole.Main },
                ..guests.Select(g => new ArtistWithRole { Artist = g, Role = ArtistRole.Guest }),
            ],
            SearchText = "",
            CreatedAt = DateTime.UtcNow,
            AudioFile = new AudioFile
            {
                FilePath = "",
                AudioMetadata = new AudioMetadata { Codec = "FLAC" },
                Library = new MusicLibrary { LibraryPath = "" },
            },
        });
    }

    // Types follow the album's credits, as after a scan
    private async Task<int> Refresh()
    {
        await AlbumCredits.Refresh(TestDatabase.Context);
        return await AlbumTypes.Refresh(TestDatabase.Context);
    }

    private async Task<AlbumType?> TypeOf(Album album) =>
        await TestDatabase.Context.Albums.AsNoTracking().Where(a => a.Id == album.Id).Select(a => a.Type).SingleAsync();

    [Fact]
    public async Task Refresh_MoreThanFourMainArtists_IsACompilation_EvenWithoutAType()
    {
        // Like "Friends": loose tracks from many artists, indexed one by one, so the album never got a type
        var friends = AddAlbum("Friends", type: null);
        for (var i = 0; i < 5; i++)
        {
            AddTrack(friends, AddArtist($"Producer {i}"));
        }
        await TestDatabase.Context.SaveChangesAsync();

        await Refresh();

        Assert.Equal(AlbumType.Compilation, await TypeOf(friends));
    }

    [Fact]
    public async Task Refresh_OneArtistWithManyGuests_IsNotACompilation()
    {
        var stormzy = AddArtist("Stormzy");
        var album = AddAlbum("Gang Signs & Prayer", type: null);
        for (var i = 0; i < 12; i++)
        {
            AddTrack(album, stormzy, AddArtist($"Guest {i}"));
        }
        await TestDatabase.Context.SaveChangesAsync();

        await Refresh();

        Assert.Equal(AlbumType.Album, await TypeOf(album));
    }

    [Fact]
    public async Task Refresh_CountsAnArtistAsMain_EvenIfTheyFirstAppearAsAGuest()
    {
        // The indexer used to count each artist by the role of their first credit only
        var artists = Enumerable.Range(0, 5).Select(i => AddArtist($"Artist {i}")).ToList();
        var album = AddAlbum("Split", AlbumType.MiniAlbum);
        AddTrack(album, artists[0], artists[1], artists[2], artists[3], artists[4]);
        foreach (var artist in artists.Skip(1))
        {
            AddTrack(album, artist);
        }
        await TestDatabase.Context.SaveChangesAsync();

        var changed = await Refresh();

        Assert.Equal(AlbumType.Compilation, await TypeOf(album));
        Assert.True(changed >= 1);
        // Nothing left to change the second time
        Assert.Equal(0, await Refresh());
    }
}
