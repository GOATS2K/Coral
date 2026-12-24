using Coral.Database.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>The user: "Users should have their own." Favourites never show for another user.</summary>
public class FavoritesPerUserTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private FavoritesService Favorites() => new(TestDatabase.Context,
        new ArtworkMappingHelper(TestDatabase.Context), new PlaylistService(TestDatabase.Context));

    private SearchService Search() => new(TestDatabase.Context, new FavoritedMappingHelper(TestDatabase.Context));

    private LibraryService Library() => new(TestDatabase.Context, new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(), Substitute.For<IEmbeddingService>(),
        new ArtworkMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context));

    private void SwitchTo(Guid userId)
    {
        TestDatabase.Context.CurrentUserId = userId;
        TestDatabase.Context.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Favourites_AreTheSignedInUsersOwn_InEveryListFlagAndCount()
    {
        var db = TestDatabase;
        var bob = db.SignIn("bob", UserRole.User);
        var alice = db.SignIn("alice");
        Assert.Equal(FavoriteResult.Added, await Favorites().AddAlbum(db.BelieveBlankPagesSingle.Id));
        Assert.Equal(FavoriteResult.Added, await Favorites().AddArtist(db.Tatora.Id));
        Assert.Equal(FavoriteResult.Added, await Favorites().AddTrack(db.Believe.Id));

        // Alice sees hers everywhere
        SwitchTo(alice);
        Assert.Equal(new Dto.Models.FavoritesSummaryDto(1, 1, 1), await Favorites().GetSummary());
        Assert.Equal([db.BelieveBlankPagesSingle.Id], (await Favorites().GetAllAlbums()).Select(a => a.Id));
        Assert.Equal([db.Believe.Id], (await Favorites().GetAllTracks()).Tracks.Select(t => t.Track.Id));
        Assert.Equal([db.Tatora.Id], (await new ArtistListService(db.Context).GetFavoriteArtists()).Select(a => a.Id));
        Assert.True((await Library().GetAlbum(db.BelieveBlankPagesSingle.Id))!.Favorited);
        Assert.True((await Library().GetAlbum(db.BelieveBlankPagesSingle.Id))!.Tracks.Single(t => t.Id == db.Believe.Id).Favorited);
        Assert.True((await Library().GetArtist(db.Tatora.Id))!.Favorited);
        var found = (await Search().Search("Tatora")).Data;
        Assert.True(found.Artists.Single(a => a.Id == db.Tatora.Id).Favorited);
        Assert.True(found.Tracks.Single(t => t.Id == db.Believe.Id).Favorited);
        Assert.True(found.Albums.Single(a => a.Id == db.BelieveBlankPagesSingle.Id).Favorited);

        // Bob sees none of them
        SwitchTo(bob);
        Assert.Equal(new Dto.Models.FavoritesSummaryDto(0, 0, 0), await Favorites().GetSummary());
        Assert.Empty(await Favorites().GetAllAlbums());
        Assert.Empty((await Favorites().GetAllTracks()).Tracks);
        Assert.Empty(await new ArtistListService(db.Context).GetFavoriteArtists());
        Assert.False((await Library().GetAlbum(db.BelieveBlankPagesSingle.Id))!.Favorited);
        Assert.False((await Library().GetAlbum(db.BelieveBlankPagesSingle.Id))!.Tracks.Single(t => t.Id == db.Believe.Id).Favorited);
        Assert.False((await Library().GetArtist(db.Tatora.Id))!.Favorited);
        found = (await Search().Search("Tatora")).Data;
        Assert.False(found.Artists.Single(a => a.Id == db.Tatora.Id).Favorited);
        Assert.False(found.Tracks.Single(t => t.Id == db.Believe.Id).Favorited);
        Assert.False(found.Albums.Single(a => a.Id == db.BelieveBlankPagesSingle.Id).Favorited);

        // Bob's own favourite and removal leave Alice's alone
        Assert.Equal(FavoriteResult.Added, await Favorites().AddAlbum(db.BelieveBlankPagesSingle.Id));
        await Favorites().RemoveAlbum(db.BelieveBlankPagesSingle.Id);
        await Favorites().RemoveArtist(db.Tatora.Id);
        await Favorites().RemoveTrack(db.Believe.Id);
        SwitchTo(alice);
        Assert.Equal(new Dto.Models.FavoritesSummaryDto(1, 1, 1), await Favorites().GetSummary());

        // One Liked Songs each, made on the first like
        Assert.Equal(1, await db.Context.Playlists.CountAsync(p => p.Type == PlaylistType.LikedSongs && p.UserId == alice));
        Assert.Equal(1, await db.Context.Playlists.CountAsync(p => p.Type == PlaylistType.LikedSongs && p.UserId == bob));
    }

    [Fact]
    public async Task LikedSongs_AnotherUsersEntry_CantBeReordered()
    {
        var db = TestDatabase;
        var bob = db.SignIn("bob", UserRole.User);
        var alice = db.SignIn("alice");
        await Favorites().AddTrack(db.Believe.Id);
        await Favorites().AddTrack(db.BlankPages.Id);
        var entry = await db.Context.PlaylistTracks.Where(pt => pt.TrackId == db.Believe.Id).Select(pt => pt.Id).SingleAsync();

        SwitchTo(bob);
        Assert.False(await new PlaylistService(db.Context).ReorderTrack(entry, 1));
        SwitchTo(alice);
        Assert.True(await new PlaylistService(db.Context).ReorderTrack(entry, 1));
    }

    [Fact]
    public async Task ArtistMerge_MovesEachUsersFavourite_AndUndoGivesEachTheirsBack()
    {
        var db = TestDatabase;
        var bob = db.SignIn("bob", UserRole.User);
        var alice = db.SignIn("alice");
        // Alice favourites Lenzman (kept); Bob favourites Slay (merged into Lenzman)
        db.Context.FavoriteArtists.Add(new FavoriteArtist { Id = Guid.NewGuid(), ArtistId = db.Lenzman.Id, UserId = alice });
        db.Context.FavoriteArtists.Add(new FavoriteArtist { Id = Guid.NewGuid(), ArtistId = db.Slay.Id, UserId = bob });
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();
        var names = new ArtistNamesService(db.Context, new ArtistListService(db.Context), new ScanChannel(),
            Substitute.For<ILogger<ArtistNamesService>>());

        var merge = await names.Merge(db.Lenzman.Id, [db.Slay.Id]);
        Assert.Equal(ArtistNamesOutcome.Done, merge.Outcome);
        var all = db.Context.FavoriteArtists.IgnoreQueryFilters();
        Assert.Equal(new HashSet<Guid> { alice, bob },
            (await all.Where(f => f.ArtistId == db.Lenzman.Id).Select(f => f.UserId).ToListAsync()).ToHashSet());

        Assert.True(await names.Undo(merge.RuleId, ArtistNameRuleKind.Merge));
        Assert.Equal([alice], await all.Where(f => f.ArtistId == db.Lenzman.Id).Select(f => f.UserId).ToListAsync());
        var slay = await db.Context.Artists.Where(a => a.Name == "Slay").Select(a => a.Id).SingleAsync();
        Assert.Equal([bob], await all.Where(f => f.ArtistId == slay).Select(f => f.UserId).ToListAsync());
    }
}
