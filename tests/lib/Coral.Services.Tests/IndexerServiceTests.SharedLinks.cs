using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Where the link of a shared album goes when new tags give the album another id (SharedLinkAlbums).</summary>
public partial class IndexerServiceTests
{
    private async Task<Guid> Shared(string trackPath)
    {
        var albumId = (await TrackAt(trackPath)).AlbumId;
        var link = new SharedLink
        {
            Id = Guid.NewGuid(), Token = Guid.NewGuid().ToString("N"), AlbumId = albumId,
            TrackIds = await TestDatabase.Context.Tracks.Where(t => t.AlbumId == albumId).Select(t => t.Id).ToListAsync(),
        };
        TestDatabase.Context.SharedLinks.Add(link);
        await TestDatabase.Context.SaveChangesAsync();
        return link.Id;
    }

    private Task<SharedLink> LinkOf(Guid id) => TestDatabase.Context.SharedLinks.AsNoTracking().SingleAsync(l => l.Id == id);

    [Fact]
    public async Task ASharedAlbumsLink_FollowsARename_AlsoOverTwoScans()
    {
        var folder = NewFolder();
        var one = await Song(folder, "Low Tide", "Neptune", "One");
        var two = await Song(folder, "Low Tide", "Neptune", "Two", 1);
        var library = await Added(folder);
        var link = await Shared(one);
        var before = (await TrackAt(one)).AlbumId;

        await Tag(one, "High Tide", "Neptune", "Neptune", "One");
        await Rescan(library);
        Assert.Equal((await TrackAt(two)).AlbumId, (await LinkOf(link)).AlbumId);

        await Tag(two, "High Tide", "Neptune", "Neptune", "Two");
        await Rescan(library);

        var after = await LinkOf(link);
        Assert.Null(after.EndsAt);
        Assert.NotEqual(before, after.AlbumId);
        Assert.Equal((await TrackAt(one)).AlbumId, after.AlbumId);
    }

    [Fact]
    public async Task ASharedSinglesLink_Ends_WhenTheSingleJoinsABiggerAlbum()
    {
        var folder = NewFolder();
        var single = await Song(Path.Combine(folder, "Single"), "One (Single)", "Neptune", "One");
        var other = await Song(Path.Combine(folder, "Album"), "High Tide", "Neptune", "Two", 1);
        var library = await Added(folder);
        var link = await Shared(single);

        await Tag(single, "High Tide", "Neptune", "Neptune", "One");
        await Rescan(library);

        var bigger = (await TrackAt(other)).AlbumId;
        Assert.Equal(bigger, (await TrackAt(single)).AlbumId);
        var after = await LinkOf(link);
        Assert.NotNull(after.EndsAt);
        Assert.NotEqual(bigger, after.AlbumId);
    }

    [Fact]
    public async Task ASharedAlbumsLink_Waits_WhenOnlyABonusTrackIsLeft()
    {
        var folder = NewFolder();
        var album = Path.Combine(folder, "Album");
        await Song(album, "Low Tide", "Neptune", "One");
        await Song(album, "Low Tide", "Neptune", "Two", 1);
        var bonus = await Song(Path.Combine(folder, "Bonus"), "Low Tide", "Neptune", "Three", 2);
        var library = await Added(folder);
        var link = await Shared(bonus);
        var shared = (await LinkOf(link)).AlbumId;
        Assert.Equal(3, (await LinkOf(link)).TrackIds.Count);

        await Tag(bonus, "Bonus", "Neptune", "Neptune", "Three");
        await Rescan(library);
        Directory.Delete(album, recursive: true);
        await Rescan(library);

        var after = await LinkOf(link);
        Assert.Equal(shared, after.AlbumId);
        Assert.NotEqual(shared, (await TrackAt(bonus)).AlbumId);
        Assert.Null(after.EndsAt);
    }
}
