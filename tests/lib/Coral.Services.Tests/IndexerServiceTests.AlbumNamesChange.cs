using Coral.Database.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// A change of the choice for albums without a name on data as real libraries have it: files that broke, artists known
/// only from loose files, folders that share an album, albums an older Coral stored.
/// </summary>
public partial class IndexerServiceTests
{
    private async Task<List<IndexEvent>> RegroupEvents(MusicLibrary library)
    {
        var events = new List<IndexEvent>();
        await foreach (var indexEvent in CreateServices().IndexerService.RegroupLooseFiles(library))
            events.Add(indexEvent);
        TestDatabase.Context.ChangeTracker.Clear();
        return events;
    }

    private async Task<AlbumCounts> CountsOf(MusicLibrary library)
    {
        var counts = await CreateServices().IndexerService.CountAlbums(library.Id);
        TestDatabase.Context.ChangeTracker.Clear();
        return counts!;
    }

    private async Task<Guid> ArtistIdOf(string name) =>
        await TestDatabase.Context.Artists.Where(a => a.Name == name).Select(a => a.Id).SingleAsync();

    /// <summary>The file has 0 bytes from now on, with the write time it had, so no scan reads it again.</summary>
    private static void Empty(string file)
    {
        var writtenAt = File.GetLastWriteTimeUtc(file);
        File.WriteAllBytes(file, []);
        File.SetLastWriteTimeUtc(file, writtenAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // every file of the folder
    public async Task AFileWithoutAudio_IsGroupedByItsStoredTags_AndTheChangeEnds(bool all)
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One", year: 1999);
        var two = await Loose(Path.Combine(root, "Downloads"), "2.flac", "Bo", "Two", year: 1999);
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        Empty(two);
        if (all) Empty(one);
        var before = await StateOf(root);

        await Change(library, AlbumsWithoutName.UnknownAlbum);

        Assert.Equal(UnknownName, await AlbumNameOf(one));
        Assert.Equal("unknown:Bo", (await AlbumOf(two)).GroupKey);
        Assert.Empty(await RegroupEvents(library));   // nothing is left to read

        await Change(library, AlbumsWithoutName.FolderName);

        Assert.Equal(before, await StateOf(root));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task AFileWithoutAudio_DoesNotSplitAFolderWithOnePicture()
    {
        var root = NewLibraryFolder();
        var files = new List<string>();
        for (var i = 0; i < 3; i++)
            files.Add(await Loose(Path.Combine(root, "Tape"), $"{i}.flac", $"Artist {i}", $"Side {i}", SolidPng(SkiaSharp.SKColors.Lime)));
        // And one that is an album of its own
        var night = await Loose(Path.Combine(root, "Mixes"), "night.flac", "Ana", "Night", SolidPng(SkiaSharp.SKColors.Blue));
        await Loose(Path.Combine(root, "Mixes"), "plain.flac", "Ana", "Plain");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        Empty(files[1]);
        Empty(night);
        var before = await StateOf(root);

        await Change(library, AlbumsWithoutName.UnknownAlbum);

        Assert.All(files, f => Assert.Equal(before.Single(t => t.Path == f), StateOf(root).Result.Single(t => t.Path == f)));
        Assert.Equal("Night", await AlbumNameOf(night));
        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal(before, await StateOf(root));
    }

    [Fact]
    public async Task AFileInUse_IsTheOnlyOneTriedAgain()
    {
        var root = NewLibraryFolder();
        var busy = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        await Loose(Path.Combine(root, "Downloads"), "2.flac", "Ana", "Two");
        await Loose(Path.Combine(root, "More"), "3.flac", "Ana", "Three");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        await Choose(library, AlbumsWithoutName.UnknownAlbum);

        await using (new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(2, (await RegroupEvents(library)).Count);
            Assert.Empty(await RegroupEvents(library));
            Assert.True(await Pending(library));
        }

        // Its folder is read whole: what one file gives depends on the others
        Assert.Equal(2, (await RegroupEvents(library)).Count);
        Assert.Equal(UnknownName, await AlbumNameOf(busy));
        Assert.False(await Pending(library));
    }

    private async Task Scan(MusicLibrary library)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // the files of the artist with most tracks are gone too, before the scan
    public async Task AFileDeletedBeforeTheChange_ItsAlbumsOldIdAndFavouriteFollowTheOthers(bool moreGone)
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Downloads");
        var one = await Loose(folder, "1.flac", "Ana", "One");
        var two = await Loose(folder, "2.flac", "Ana", "Two");
        var three = await Loose(folder, "3.flac", "Bo", "Three");
        var gone = await Loose(folder, "4.flac", "Cy", "Four");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var downloads = await AlbumIdOf(one);
        await Favorite(downloads, me);
        File.Delete(gone);

        await Choose(library, AlbumsWithoutName.UnknownAlbum);
        await Regroup(library);
        Assert.True(await Pending(library));
        Assert.Equal(downloads, await AlbumIdOf(gone));
        if (moreGone)
        {
            File.Delete(one);
            File.Delete(two);
        }
        await Scan(library);

        Assert.False(await Pending(library));
        var follows = await AlbumIdOf(moreGone ? three : one);
        Assert.Equal(follows, await AlbumRedirects.Resolve(TestDatabase.Context, downloads));
        Assert.Equal([follows], await FavoritesOf(me));
        Assert.Empty(await TestDatabase.Context.AlbumMoves.ToListAsync());

        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal(downloads, await AlbumIdOf(three));
        Assert.Equal([downloads], await FavoritesOf(me));
        await AssertNoOrphans();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // it never opens: it is deleted
    public async Task AFileInUseDuringWholeScans_ItsAlbumsOldIdAndFavouriteFollowMostTracks(bool deleted)
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        await Loose(Path.Combine(root, "Downloads"), "2.flac", "Ana", "Two");
        var busy = await Loose(Path.Combine(root, "Downloads"), "3.flac", "Bo", "Three");
        var otherRoot = NewLibraryFolder();
        await Loose(Path.Combine(otherRoot, "More"), "1.flac", "Di", "Else");
        var library = LibraryAt(root);
        var other = LibraryAt(otherRoot);
        await ScanLibrary(CreateServices(), library);
        await ScanLibrary(CreateServices(), other);
        var downloads = await AlbumIdOf(one);
        await Favorite(downloads, me);
        await Choose(library, AlbumsWithoutName.UnknownAlbum);

        await using (new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Scan(library);
            // Neither another scan nor another folder's change and scan forgets the moves
            await Scan(library);
            await Change(other, AlbumsWithoutName.UnknownAlbum);
            await Scan(other);
            Assert.True(await Pending(library));
            Assert.Equal([downloads], await FavoritesOf(me));
        }
        if (deleted) File.Delete(busy);
        await Scan(library);

        Assert.False(await Pending(library));
        var ana = await AlbumIdOf(one);
        Assert.Equal(ana, await AlbumRedirects.Resolve(TestDatabase.Context, downloads));
        Assert.Equal([ana], await FavoritesOf(me));
        Assert.Empty(await TestDatabase.Context.AlbumMoves.ToListAsync());

        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal(downloads, await AlbumIdOf(one));
        Assert.Equal([downloads], await FavoritesOf(me));
        await AssertNoOrphans();
    }

    [Theory]
    [InlineData(1, false)]    // in the first folder
    [InlineData(3, false)]    // in the second one
    [InlineData(4, false)]    // every track moved
    [InlineData(3, true)]     // a scan comes before the job
    [InlineData(4, true)]
    public async Task AKillThenTheOldChoiceAgain_IsAsItWas(int afterEvents, bool scanNext)
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        foreach (var folder in new[] { "Downloads", "More" })
        {
            await Loose(Path.Combine(root, folder), "1.flac", "Ana", $"{folder} 1");
            await Loose(Path.Combine(root, folder), "2.flac", "Bo", $"{folder} 2");
            await File.WriteAllBytesAsync(Path.Combine(root, folder, "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));
        }
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var day = 1;
        foreach (var album in (await StateOf(root)).Select(t => t.AlbumId).Distinct())
            await Date(album, Day(2024, day++));
        var before = await StateOf(root);
        await Favorite(before[0].AlbumId, me);

        await Choose(library, AlbumsWithoutName.UnknownAlbum);
        await Kill(CreateServices().IndexerService.RegroupLooseFiles(library), afterEvents);
        Assert.Contains(await StateOf(root), t => t.Album == UnknownName);
        await Choose(library, AlbumsWithoutName.FolderName);
        if (scanNext)
            await Scan(library);
        else
            await Regroup(library);

        Assert.False(await Pending(library));
        Assert.Equal(before, await StateOf(root));
        Assert.Equal([before[0].AlbumId], await FavoritesOf(me));
        Assert.Empty(await TestDatabase.Context.AlbumMoves.ToListAsync());
        await AssertNoOrphans();
    }

    [Fact]
    public async Task AFileThatStaysClosed_TheFavouriteGoesBackOnce()
    {
        var me = TestDatabase.SignIn();
        var friend = TestDatabase.SignIn("friend", UserRole.User);
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var closed = await Loose(Path.Combine(root, "More"), "2.flac", "Ana", "Two");
        // Most of the artist's tracks: where a favourite on the Unknown Album would go
        for (var i = 0; i < 4; i++)
            await Loose(Path.Combine(root, "Big"), $"{i}.flac", "Ana", $"Big {i}");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var downloads = await AlbumIdOf(one);
        await Favorite(downloads, me);
        await Favorite(downloads, friend);
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        var unknown = await AlbumIdOf(one);

        await using (new FileStream(closed, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Choose(library, AlbumsWithoutName.FolderName);
            await Regroup(library);
            Assert.True(await Pending(library));
            Assert.Equal(unknown, await AlbumIdOf(closed));
            Assert.Equal(new[] { downloads, unknown }.Order(), (await FavoritesOf(me)).Order());

            await TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters()
                .Where(f => f.UserId == me && f.AlbumId == downloads).ExecuteDeleteAsync();
            for (var i = 0; i < 2; i++)
            {
                await Scan(library);
                Assert.Equal([unknown], await FavoritesOf(me));
                Assert.Equal(new[] { downloads, unknown }.Order(), (await FavoritesOf(friend)).Order());
            }
        }

        // It opens: the Unknown Album goes, and its favourite doesn't move on to the biggest folder
        await Scan(library);
        Assert.False(await Pending(library));
        Assert.Empty(await FavoritesOf(me));
        Assert.Equal([downloads], await FavoritesOf(friend));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task AnUnknownAlbumThatStays_ReturnsTheFavouriteAfterEachChange()
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var otherRoot = NewLibraryFolder();
        var two = await Loose(Path.Combine(otherRoot, "Loose"), "2.flac", "Ana", "Two");
        var library = LibraryAt(root);
        var other = LibraryAt(otherRoot, AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), library);
        await ScanLibrary(CreateServices(), other);
        var downloads = await AlbumIdOf(one);
        var shared = await AlbumIdOf(two);
        await Favorite(downloads, me);

        for (var round = 0; round < 2; round++)
        {
            await Change(library, AlbumsWithoutName.UnknownAlbum);
            Assert.Equal([shared], await FavoritesOf(me));
            // It stands for Downloads again, so it moves on with the tracks
            Assert.False(await TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters()
                .Where(f => f.UserId == me && f.AlbumId == shared).Select(f => f.WentBack).SingleAsync());
            await Change(library, AlbumsWithoutName.FolderName);
            Assert.Equal(new[] { downloads, shared }.Order(), (await FavoritesOf(me)).Order());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // a kill after the moves, then a scan
    public async Task AnArtistKnownOnlyFromLooseFiles_KeepsTheirIdAndFavourite(bool killed)
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        await Loose(Path.Combine(root, "Downloads"), "1.flac", "Yan", "One", albumArtist: "Xio");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var xio = await ArtistIdOf("Xio");
        var yan = await ArtistIdOf("Yan");
        TestDatabase.Context.FavoriteArtists.Add(new FavoriteArtist { ArtistId = xio, UserId = me, CreatedAt = Day(2025, 1) });
        await TestDatabase.Context.SaveChangesAsync();

        foreach (var choice in new[] { AlbumsWithoutName.UnknownAlbum, AlbumsWithoutName.FolderName })
        {
            await Choose(library, choice);
            if (killed)
            {
                await Kill(CreateServices().IndexerService.RegroupLooseFiles(library), 1);
                await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == library.Id));
                TestDatabase.Context.ChangeTracker.Clear();
            }
            else
            {
                await Regroup(library);
            }
            Assert.Equal(xio, await ArtistIdOf("Xio"));
            Assert.Equal(yan, await ArtistIdOf("Yan"));
            Assert.Equal(xio, await TestDatabase.Context.FavoriteArtists.IgnoreQueryFilters().Where(f => f.UserId == me).Select(f => f.ArtistId).SingleAsync());
            await AssertNoOrphans();
        }
    }

    [Theory]
    [InlineData("A", "B", false)]
    [InlineData("B", "A", false)]
    [InlineData("A", "B", true)]
    [InlineData("B", "A", true)]
    public async Task TwoFoldersOfOneAlbum_OneWithTheCover_KeepItThereAndBack(string withCover, string without, bool folderImage)
    {
        // The same folder name and album artist: one album. Only one of the folders has a picture for it
        var root = NewLibraryFolder();
        var picture = folderImage ? null : SolidPng(SkiaSharp.SKColors.Lime);
        await Loose(Path.Combine(root, withCover, "Singles"), "1.flac", "Ana", "One", picture, albumArtist: "Ana");
        await Loose(Path.Combine(root, withCover, "Singles"), "2.flac", "Ana", "Two", picture, albumArtist: "Ana");
        if (folderImage)
            await File.WriteAllBytesAsync(Path.Combine(root, withCover, "Singles", "cover.jpg"), SolidPng(SkiaSharp.SKColors.Lime));
        await Loose(Path.Combine(root, without, "Singles"), "3.flac", "Ana", "Three", albumArtist: "Ana");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var before = await StateOf(root);
        Assert.Single(before.Select(t => t.AlbumId).Distinct());
        Assert.NotNull(before[0].Cover);

        await Change(library, AlbumsWithoutName.UnknownAlbum);
        await Change(library, AlbumsWithoutName.FolderName);

        Assert.Equal(before, await StateOf(root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoFoldersOfOneAlbum_EachWithACover_ShowTheFirstFoldersInAnyListingOrder(bool lastFolderFirst)
    {
        // A file system lists folders in any order
        var root = NewLibraryFolder();
        var first = SolidPng(SkiaSharp.SKColors.Lime);
        await Loose(Path.Combine(root, "A", "Singles"), "1.flac", "Ana", "One", first, albumArtist: "Ana");
        var second = SolidPng(SkiaSharp.SKColors.Blue);
        await Loose(Path.Combine(root, "B", "Singles"), "2.flac", "Ana", "Two", second, albumArtist: "Ana");
        var library = LibraryAt(root);
        library.Id = Guid.NewGuid();
        TestDatabase.Context.MusicLibraries.Add(library);
        await TestDatabase.Context.SaveChangesAsync();
        var services = CreateServices();
        var files = (await services.DirectoryScanner.ListFiles(library, false)).OrderBy(f => f.FullName, StringComparer.Ordinal);
        var listed = lastFolderFirst ? files.Reverse() : files;

        await foreach (var _ in services.IndexerService.IndexDirectoryGroups(
                           DirectoryScanner.Group(listed).ToAsyncEnumerable(), library, CancellationToken.None)) { }
        await services.IndexerService.FinalizeIndexing(library, CancellationToken.None);

        var before = await StateOf(root);
        Assert.Single(before.Select(t => t.AlbumId).Distinct());
        var cover = (await CoverOf(before[0].Path)).GetPath(ArtworkSize.Original)!;
        Assert.True(ArtworkImage.SamePicture(cover, first));
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        Assert.Equal(2, (await StateOf(root)).Select(t => t.AlbumId).Distinct().Count());
        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal(before, await StateOf(root));
    }

    [Fact]
    public async Task AnAlbumAnOlderCoralStored_ItsOldIdFavouriteAndDateGoToTheAlbumItsTracksAreOn()
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        // The artist's Unknown Album gets most of its tracks from another folder
        for (var i = 0; i < 5; i++)
            await Loose(Path.Combine(root, "Big"), $"{i}.flac", "Ana", $"Big {i}", year: 2001);
        var small = await Loose(Path.Combine(root, "Small"), "1.flac", "Ana", "Small", year: 2005);
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var old = await AlbumIdOf(small);
        var big = await AlbumIdOf(Path.Combine(root, "Big", "0.flac"));
        await Date(old, Day(2020, 5));
        await Date(big, Day(2019, 5));
        // Stored with another year than its file gives now: the way back makes a new album
        await TestDatabase.Context.Albums.Where(a => a.Id == old).ExecuteUpdateAsync(set => set.SetProperty(a => a.ReleaseYear, 1990));
        await Favorite(old, me);

        await Change(library, AlbumsWithoutName.UnknownAlbum);
        var unknown = await AlbumIdOf(small);
        Assert.Equal([unknown], await FavoritesOf(me));
        await Change(library, AlbumsWithoutName.FolderName);

        var now = await AlbumOf(small);
        Assert.NotEqual(old, now.Id);
        Assert.Equal(Day(2020, 5), now.CreatedAt);
        Assert.Equal(now.Id, await AlbumRedirects.Resolve(TestDatabase.Context, old));
        Assert.Equal(big, await AlbumRedirects.Resolve(TestDatabase.Context, unknown));
        Assert.Equal([now.Id], await FavoritesOf(me));

        // From then on it is stable
        var before = await StateOf(root);
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal(before, await StateOf(root));
        Assert.Equal(now.Id, await AlbumRedirects.Resolve(TestDatabase.Context, old));
        Assert.Equal([now.Id], await FavoritesOf(me));

        // A favourite removed since then never comes back
        await TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters().Where(f => f.UserId == me).ExecuteDeleteAsync();
        await Favorite(big, me);
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal([big], await FavoritesOf(me));
    }

    [Fact]
    public async Task AnOldAlbumWhoseFilesAreGone_OpensNoOtherAlbum()
    {
        var root = NewLibraryFolder();
        for (var i = 0; i < 5; i++)
            await Loose(Path.Combine(root, "Big"), $"{i}.flac", "Ana", $"Big {i}");
        var small = await Loose(Path.Combine(root, "Small"), "1.flac", "Ana", "Small");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var old = await AlbumIdOf(small);
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        File.Delete(small);
        await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == library.Id));

        await Change(library, AlbumsWithoutName.FolderName);

        Assert.Null(await AlbumRedirects.Resolve(TestDatabase.Context, old));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ThereAndBack_OfARandomLibrary_IsAsItWas_AndTheCountsAreRight(int seed)
    {
        var random = new Random(seed);
        var root = NewLibraryFolder();
        byte[]?[] pictures = [null, null, SolidPng(SkiaSharp.SKColors.Lime), SolidPng(SkiaSharp.SKColors.Blue)];
        string[] artists = ["Ana", "Bo", "Ana feat. Bo", ""];
        for (var folder = 0; folder < 14; folder++)
        {
            // Few folder names, so folders share albums
            var path = Path.Combine(root, $"{folder:D2}", $"Name {random.Next(3)}");
            var onePicture = random.Next(3) == 0 ? pictures[2 + random.Next(2)] : null;
            var albumArtist = random.Next(2) == 0 ? "Ana" : "";
            for (var i = 0; i < 1 + random.Next(3); i++)
            {
                await Loose(path, $"{i}.flac", artists[random.Next(4)], $"Tune {folder}-{i}", onePicture ?? pictures[random.Next(4)],
                    albumArtist, random.Next(2) == 0 ? 0 : 1999 + random.Next(2));
            }
            if (random.Next(3) == 0)
                await Tag(CopyTestFile(path, 1, "9.flac"), "Named", "Cy", "Cy", $"Named {folder}");
            if (random.Next(3) == 0)
                await File.WriteAllBytesAsync(Path.Combine(path, "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));
        }
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var day = 1;
        foreach (var album in (await StateOf(root)).Select(t => t.AlbumId).Distinct())
            await Date(album, Day(2024, day++));
        var before = await StateOf(root);
        static int Albums(List<TrackState> tracks) => tracks.Select(t => t.AlbumId).Distinct().Count();

        for (var round = 0; round < 2; round++)
        {
            var counted = await CountsOf(library);
            await Change(library, AlbumsWithoutName.UnknownAlbum);
            var there = await StateOf(root);
            Assert.Equal(new AlbumCounts(AlbumsWithoutName.FolderName, Albums(before), Albums(there)), counted);
            Assert.Equal(new AlbumCounts(AlbumsWithoutName.UnknownAlbum, Albums(there), Albums(before)), await CountsOf(library));
            await Change(library, AlbumsWithoutName.FolderName);
            Assert.Equal(before, await StateOf(root));
        }
        await AssertNoOrphans();
    }

    [Fact]
    public async Task AlbumCounts_AreTheOnesAfterTheChange_AndChangeNothing()
    {
        var root = await EveryKindOfFolder();
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var before = await StateOf(root);

        var counts = await CountsOf(library);

        Assert.Equal(before, await StateOf(root));
        Assert.False(await Pending(library));
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        var there = await StateOf(root);
        Assert.Equal(before.Select(t => t.AlbumId).Distinct().Count(), counts.Albums);
        Assert.Equal(there.Select(t => t.AlbumId).Distinct().Count(), counts.AlbumsWithOtherChoice);

        // Not scanned to the end yet, or not in Coral: not known
        await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.LastScan, default(DateTime)));
        Assert.Null(await CreateServices().IndexerService.CountAlbums(library.Id));
        Assert.Null(await CreateServices().IndexerService.CountAlbums(Guid.NewGuid()));
    }
}
