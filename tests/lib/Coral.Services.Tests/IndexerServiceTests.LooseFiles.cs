using Coral.Database.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Loose files (no album tag) with their own pictures (LooseFiles). An invented folder of mixes.</summary>
public partial class IndexerServiceTests
{
    private static bool IsBlue(Pixel? p) => p is { B: > 200, R: < 50, G: < 50 };
    private static bool IsGreen(Pixel? p) => p is { G: > 200, R: < 50, B: < 50 };
    private static bool IsYellow(Pixel? p) => p is { R: > 200, G: > 200, B: < 50 };

    /// <summary>A loose file: no album tag, a title, and the picture given (or none).</summary>
    private async Task<string> Mix(string folder, int index, string name, string title, byte[]? picture)
    {
        var file = CopyTestFile(folder, index, name);
        await Tag(file, "", "Invented DJ", "", title, picture);
        return file;
    }

    /// <summary>A JPEG cut off halfway, as a download that stopped writes it: its header reads, its pixels don't.</summary>
    private static byte[] CutPicture()
    {
        using var bitmap = new SkiaSharp.SKBitmap(200, 200);
        for (var x = 0; x < 200; x++)
        for (var y = 0; y < 200; y++)
            bitmap.SetPixel(x, y, new SkiaSharp.SKColor((byte)x, (byte)y, (byte)(x ^ y)));
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        var whole = data.ToArray();
        return whole[..(whole.Length / 2)];
    }

    private async Task<string> AlbumNameOf(string path) =>
        await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == path).Select(t => t.Album.Name).SingleAsync();

    private async Task<DateTime> AddedDateOf(Guid albumId) =>
        (await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId)).CreatedAt;

    [Fact]
    public void CutPicture_DoesNotDecodeCompletely_AWholeOneDoes()
    {
        Assert.False(ArtworkImage.DecodesCompletely(CutPicture()));
        Assert.True(ArtworkImage.DecodesCompletely(SolidPng(SkiaSharp.SKColors.Blue)));
    }

    [Fact]
    public async Task ScanLibrary_LooseFilesWithTheirOwnPictures_AreAlbumsOfTheirOwn_TheRestHasNoCover()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var folder = Path.Combine(library, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Lime));
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", null);
        var dub = await Mix(folder, 1, "dub-01.flac", "Untitled Dub", null);

        await ScanLibrary(services, LibraryAt(library));
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal("Night Drive Mix", await AlbumNameOf(night));
        Assert.Equal("Harbour Session", await AlbumNameOf(harbour));
        Assert.Equal("Radio Mixes", await AlbumNameOf(rooftop));
        Assert.Equal(await AlbumIdOf(rooftop), await AlbumIdOf(dub));
        Assert.True(IsBlue(await ArtworkColourOf(await AlbumIdOf(night))));
        Assert.True(IsGreen(await ArtworkColourOf(await AlbumIdOf(harbour))));
        Assert.Null(await ArtworkColourOf(await AlbumIdOf(rooftop)));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_LooseFilesBesideAFolderImage_SplitOut_TheFolderAlbumKeepsTheImage()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var folder = Path.Combine(library, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Lime));
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", null);
        await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));

        await ScanLibrary(services, LibraryAt(library));
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.True(IsBlue(await ArtworkColourOf(await AlbumIdOf(night))));
        Assert.True(IsGreen(await ArtworkColourOf(await AlbumIdOf(harbour))));
        Assert.Equal("Radio Mixes", await AlbumNameOf(rooftop));
        Assert.True(IsYellow(await ArtworkColourOf(await AlbumIdOf(rooftop))));
    }

    [Fact]
    public async Task ScanLibrary_LooseFilesWithOneSamePicture_StayOneAlbumWithIt()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var folder = Path.Combine(library, "Radio Mixes");
        var files = new List<string>();
        for (var i = 0; i < 3; i++)
            files.Add(await Mix(folder, i, $"{i}.flac", $"Episode {i}", SolidPng(SkiaSharp.SKColors.Blue)));

        await ScanLibrary(services, LibraryAt(library));
        TestDatabase.Context.ChangeTracker.Clear();

        var album = await AlbumIdOf(files[0]);
        foreach (var file in files)
            Assert.Equal(album, await AlbumIdOf(file));
        Assert.Equal("Radio Mixes", await AlbumNameOf(files[0]));
        Assert.True(IsBlue(await ArtworkColourOf(album)));
    }

    [Theory]
    [InlineData(true)]    // a cut picture
    [InlineData(false)]   // no picture
    public async Task ScanLibrary_OneLooseFileWithoutAUsablePicture_SplitsTheOthersOut(bool cut)
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var folder = Path.Combine(library, "Radio Mixes");
        var blue = new List<string>();
        for (var i = 0; i < 3; i++)
            blue.Add(await Mix(folder, i, $"{i}.flac", $"Episode {i}", SolidPng(SkiaSharp.SKColors.Blue)));
        var odd = await Mix(folder, 3, "odd.flac", "Episode 3", cut ? CutPicture() : null);

        await ScanLibrary(services, LibraryAt(library));
        TestDatabase.Context.ChangeTracker.Clear();

        var albums = new HashSet<Guid>();
        foreach (var file in blue)
        {
            albums.Add(await AlbumIdOf(file));
            Assert.Equal($"Episode {Path.GetFileNameWithoutExtension(file)}", await AlbumNameOf(file));
            Assert.True(IsBlue(await ArtworkColourOf(await AlbumIdOf(file))));
        }
        Assert.Equal(3, albums.Count);
        Assert.Equal("Radio Mixes", await AlbumNameOf(odd));
        Assert.Null(await ArtworkColourOf(await AlbumIdOf(odd)));
    }

    [Theory]
    [InlineData("")] // a loose file gets an album tag
    [InlineData("Night Drives")]
    public async Task ScanLibrary_AChangedAlbumTag_KeepsTheAddedDate_ANewFileIsNew(string album)
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var night = CopyTestFile(Path.Combine(root, "Downloads"), 0, "night.flac");
        await Tag(night, album, "Invented DJ", "", "Night Drive", null);
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        var before = await AlbumIdOf(night);
        var added = new DateTime(2024, 3, 3, 0, 0, 0, DateTimeKind.Utc);
        await TestDatabase.Context.Albums.Where(a => a.Id == before).ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, added));
        TestDatabase.Context.ChangeTracker.Clear();

        await Tag(night, "Night Drive (Bootleg)", "Invented DJ", "Invented DJ", "Night Drive", null);
        var harbour = CopyTestFile(Path.Combine(root, "Harbour"), 1, "harbour.flac");
        await Tag(harbour, "Harbour", "Invented Band", "Invented Band", "Shore", null);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal("Night Drive (Bootleg)", await AlbumNameOf(night));
        Assert.NotEqual(before, await AlbumIdOf(night));
        Assert.Equal(added, await AddedDateOf(await AlbumIdOf(night)));
        Assert.True(await AddedDateOf(await AlbumIdOf(harbour)) > added);
    }

    [Fact]
    public async Task ScanLibrary_ANewLooseFile_SplitsTheOthersOut_KeepingPlaysPlaylistsFavouritesAndTheAddedDate()
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Blue));
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        var folderAlbum = await AlbumIdOf(night);
        Assert.Equal(folderAlbum, await AlbumIdOf(harbour));
        var added = new DateTime(2024, 3, 3, 0, 0, 0, DateTimeKind.Utc);
        await TestDatabase.Context.Albums.Where(a => a.Id == folderAlbum).ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, added));
        var track = await TestDatabase.Context.Tracks.SingleAsync(t => t.AudioFile.FilePath == night);
        var me = TestDatabase.SignIn();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = folderAlbum, UserId = me, CreatedAt = DateTime.UtcNow });
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = me, TrackId = track.Id, PlayedAt = DateTime.UtcNow });
        TestDatabase.Context.Playlists.Add(new Playlist
        {
            Name = "Mine", Description = "", UserId = me,
            Tracks = [new PlaylistTrack { TrackId = track.Id, Position = 0 }],
        });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        // A mix without a picture: the two blue ones are no longer one album's
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", null);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(folderAlbum, await AlbumIdOf(rooftop));
        Assert.Null(await ArtworkColourOf(folderAlbum));
        Assert.Equal(added, await AddedDateOf(folderAlbum));
        foreach (var file in new[] { night, harbour })
        {
            var own = await AlbumIdOf(file);
            Assert.NotEqual(folderAlbum, own);
            Assert.True(IsBlue(await ArtworkColourOf(own)));
            Assert.Equal(added, await AddedDateOf(own));
        }
        Assert.Equal("Night Drive Mix", await AlbumNameOf(night));
        Assert.Equal(track.Id, (await TestDatabase.Context.Tracks.SingleAsync(t => t.AudioFile.FilePath == night)).Id);
        Assert.Equal([folderAlbum], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        Assert.Equal(track.Id, await TestDatabase.Context.TrackPlays.Select(p => p.TrackId).SingleAsync());
        Assert.Equal(track.Id, await TestDatabase.Context.Set<PlaylistTrack>().Select(p => p.TrackId).SingleAsync());

        // Its picture removed: Night Drive Mix goes back to the folder album, and its own album goes
        var ownNight = await AlbumIdOf(night);
        await Tag(night, "", "Invented DJ", "", "Night Drive Mix", null);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(folderAlbum, await AlbumIdOf(night));
        Assert.False(await TestDatabase.Context.Albums.AnyAsync(a => a.Id == ownNight));
        Assert.NotEqual(folderAlbum, await AlbumIdOf(harbour));
        Assert.Equal([folderAlbum], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_ALooseFileDeleted_TheOthersWithOneSamePictureAreOneAlbumAgain()
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Blue));
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", null);
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        Assert.NotEqual(await AlbumIdOf(night), await AlbumIdOf(harbour));

        File.Delete(rooftop);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var album = await AlbumIdOf(night);
        Assert.Equal(album, await AlbumIdOf(harbour));
        Assert.Equal("Radio Mixes", await AlbumNameOf(night));
        Assert.True(IsBlue(await ArtworkColourOf(album)));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_ALooseFileGetsAnAlbumTag_TheOthersWithOneSamePictureAreOneAlbumAgain()
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Blue));
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", null);
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        Assert.NotEqual(await AlbumIdOf(night), await AlbumIdOf(harbour));

        // Only this file is read again, and it is no longer loose
        await Tag(rooftop, "Rooftop Sessions", "Invented DJ", "", "Rooftop Set", null);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var album = await AlbumIdOf(night);
        Assert.Equal(album, await AlbumIdOf(harbour));
        Assert.Equal("Radio Mixes", await AlbumNameOf(night));
        Assert.True(IsBlue(await ArtworkColourOf(album)));
        Assert.Equal("Rooftop Sessions", await AlbumNameOf(rooftop));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_ALooseFileDeleted_AndTheScanStopped_TheNextScanStillRegroupsTheOthers()
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Blue));
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", null);
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        Assert.NotEqual(await AlbumIdOf(night), await AlbumIdOf(harbour));

        // Stopped right after the deleted file went, before the folder's other loose files were read again
        File.Delete(rooftop);
        using var stop = new CancellationTokenSource();
        var groups = services.DirectoryScanner.ScanLibrary(library, false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var indexEvent in services.IndexerService.IndexDirectoryGroups(groups, library, stop.Token))
            {
                if (indexEvent.Operation == IndexerOperation.Delete)
                    stop.Cancel();
            }
        });
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.NotEqual(await AlbumIdOf(night), await AlbumIdOf(harbour));

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var album = await AlbumIdOf(night);
        Assert.Equal(album, await AlbumIdOf(harbour));
        Assert.Equal("Radio Mixes", await AlbumNameOf(night));
        Assert.True(IsBlue(await ArtworkColourOf(album)));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_LibraryScannedBeforeLooseFiles_IsCorrectedOnce_ReadingOnlyItsLooseFiles()
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Blue));
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", SolidPng(SkiaSharp.SKColors.Blue));
        var real = CopyTestFile(Path.Combine(root, "Invented Band - Tides"), 1, "01.flac");
        await Tag(real, "Tides", "Invented Band", "Invented Band", "Shore", SolidPng(SkiaSharp.SKColors.Yellow));
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        var folderAlbum = await AlbumIdOf(night);
        Assert.Equal(folderAlbum, await AlbumIdOf(rooftop));
        var added = new DateTime(2024, 3, 3, 0, 0, 0, DateTimeKind.Utc);
        await TestDatabase.Context.Albums.Where(a => a.Id == folderAlbum).ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, added));
        var me = TestDatabase.SignIn();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = folderAlbum, UserId = me, CreatedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        // As an older Coral left it: one album with the blue cover, whose files have other pictures by now. The files
        // keep their write times, so a scan doesn't read them; the tracks were stored before OwnAlbumTagged.
        async Task Retag(string file, string album, string artist, string albumArtist, string title, byte[]? picture)
        {
            var written = File.GetLastWriteTimeUtc(file);
            await Tag(file, album, artist, albumArtist, title, picture);
            File.SetLastWriteTimeUtc(file, written);
        }
        await Retag(harbour, "", "Invented DJ", "", "Harbour Session", SolidPng(SkiaSharp.SKColors.Lime));
        await Retag(rooftop, "", "Invented DJ", "", "Rooftop Set", null);
        await Retag(real, "Tides (Read Again)", "Invented Band", "Invented Band", "Shore", SolidPng(SkiaSharp.SKColors.Yellow));
        await TestDatabase.Context.Tracks.ExecuteUpdateAsync(s => s.SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        TestDatabase.Context.ChangeTracker.Clear();

        // Without the flag nothing is read
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(folderAlbum, await AlbumIdOf(harbour));

        await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.LooseFilesPending, true));
        TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(services, await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal("Night Drive Mix", await AlbumNameOf(night));
        Assert.Equal("Harbour Session", await AlbumNameOf(harbour));
        Assert.True(IsBlue(await ArtworkColourOf(await AlbumIdOf(night))));
        Assert.True(IsGreen(await ArtworkColourOf(await AlbumIdOf(harbour))));
        Assert.Equal(folderAlbum, await AlbumIdOf(rooftop));
        Assert.Null(await ArtworkColourOf(folderAlbum));
        foreach (var file in new[] { night, harbour, rooftop })
            Assert.Equal(added, await AddedDateOf(await AlbumIdOf(file)));
        Assert.Equal([folderAlbum], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        // The real album wasn't read, and kept its cover
        Assert.Equal("Tides", await AlbumNameOf(real));
        Assert.True(IsYellow(await ArtworkColourOf(await AlbumIdOf(real))));
        Assert.False((await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id)).LooseFilesPending);
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_TheOneTimeCorrection_LeavesATaggedAlbumNamedLikeItsFolderAsItIs()
    {
        // QA: tracks stored before OwnAlbumTagged, in an album named like its folder, were read again, got a new album
        // (the files say one disc, the album was stored with none), today's date and no cover
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Tides");
        var shore = CopyTestFile(folder, 0, "01.flac");
        var reef = CopyTestFile(folder, 1, "02.flac");
        await Tag(shore, "Tides", "Invented Band", "", "Shore");
        await Tag(reef, "Tides", "Invented Band", "", "Reef");
        await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));
        var night = await Mix(Path.Combine(root, "Radio Mixes"), 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        var album = await AlbumIdOf(shore);
        Assert.Equal(album, await AlbumIdOf(reef));
        Assert.True(IsYellow(await ArtworkColourOf(album)));

        var added = new DateTime(2024, 3, 3, 0, 0, 0, DateTimeKind.Utc);
        await TestDatabase.Context.Albums.Where(a => a.Id == album)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, added).SetProperty(a => a.DiscTotal, 0));
        foreach (var file in new[] { shore, reef })
        {
            var written = File.GetLastWriteTimeUtc(file);
            var track = new ATL.Track(file) { DiscTotal = 1 };
            await track.SaveAsync();
            File.SetLastWriteTimeUtc(file, written);
        }
        await TestDatabase.Context.Tracks.ExecuteUpdateAsync(s => s.SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        var readTimes = await TestDatabase.Context.AudioFiles.AsNoTracking()
            .Where(f => f.FilePath == shore || f.FilePath == reef).Select(f => f.UpdatedAt).ToListAsync();
        await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.LooseFilesPending, true));
        TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(services, await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(album, await AlbumIdOf(shore));
        Assert.Equal(album, await AlbumIdOf(reef));
        var stored = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == album);
        Assert.Equal(added, stored.CreatedAt);
        Assert.Equal(0, stored.DiscTotal);
        Assert.True(IsYellow(await ArtworkColourOf(album)));
        Assert.Equal(readTimes, await TestDatabase.Context.AudioFiles.AsNoTracking()
            .Where(f => f.FilePath == shore || f.FilePath == reef).Select(f => f.UpdatedAt).ToListAsync());
        Assert.Equal(2, await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath.StartsWith(root))
            .Select(t => t.AlbumId).Distinct().CountAsync());
        Assert.False((await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id)).LooseFilesPending);
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_EveryLooseFileSplitsOut_TheFolderAlbumRedirectsToWhereItsFavouriteWent()
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Blue));
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        var folderAlbum = await AlbumIdOf(night);
        Assert.Equal(folderAlbum, await AlbumIdOf(harbour));
        var me = TestDatabase.SignIn();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = folderAlbum, UserId = me, CreatedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        // Harbour Session gets a green picture: each mix is an album of its own, and the folder album is left empty
        await Tag(harbour, "", "Invented DJ", "", "Harbour Session", SolidPng(SkiaSharp.SKColors.Lime));
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.False(await TestDatabase.Context.Albums.AnyAsync(a => a.Id == folderAlbum));
        var favourite = await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).SingleAsync();
        Assert.Contains(favourite, new[] { await AlbumIdOf(night), await AlbumIdOf(harbour) });
        Assert.Equal(favourite, await AlbumRedirects.Resolve(TestDatabase.Context, folderAlbum));

        // Night Drive Mix loses its picture: it makes the folder album again, with its old id
        await Tag(night, "", "Invented DJ", "", "Night Drive Mix", null);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(folderAlbum, await AlbumIdOf(night));
        Assert.Equal("Radio Mixes", await AlbumNameOf(night));
        Assert.Equal(folderAlbum, await AlbumRedirects.Resolve(TestDatabase.Context, folderAlbum));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_TheOneTimeCorrection_RemovesAPictureThatLeft_AlsoBesideAFileThatCantBeRead()
    {
        // QA: a folder album kept the picture of a mix that left for its own album, since one of its files couldn't be
        // read any more (stored before OwnAlbumTagged, it stays null)
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var rooftop = await Mix(folder, 1, "rooftop.flac", "Rooftop Set", SolidPng(SkiaSharp.SKColors.Blue));
        var dub = await Mix(folder, 0, "dub-01.flac", "Untitled Dub", SolidPng(SkiaSharp.SKColors.Blue));
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        var folderAlbum = await AlbumIdOf(night);
        Assert.Equal(folderAlbum, await AlbumIdOf(dub));
        Assert.True(IsBlue(await ArtworkColourOf(folderAlbum)));

        // As an older Coral left it: Rooftop Set has no picture by now, and Untitled Dub no longer reads
        async Task KeepingTheWriteTime(string file, Func<Task> change)
        {
            var written = File.GetLastWriteTimeUtc(file);
            await change();
            File.SetLastWriteTimeUtc(file, written);
        }
        await KeepingTheWriteTime(rooftop, () => Tag(rooftop, "", "Invented DJ", "", "Rooftop Set", null));
        await KeepingTheWriteTime(dub, () => File.WriteAllBytesAsync(dub, new byte[4096]));
        await TestDatabase.Context.Tracks.ExecuteUpdateAsync(s => s.SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.LooseFilesPending, true));
        TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(services, await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal("Night Drive Mix", await AlbumNameOf(night));
        Assert.True(IsBlue(await ArtworkColourOf(await AlbumIdOf(night))));
        Assert.Equal(folderAlbum, await AlbumIdOf(rooftop));
        Assert.Null(await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == dub).Select(t => t.OwnAlbumTagged).SingleAsync());
        Assert.Equal(folderAlbum, await AlbumIdOf(dub));
        Assert.Null(await ArtworkColourOf(folderAlbum));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_OneOfManyLooseFilesChanged_SavesOnlyThatOne()
    {
        var services = CreateServices();
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Radio Mixes");
        var night = await Mix(folder, 0, "night-drive.flac", "Night Drive Mix", SolidPng(SkiaSharp.SKColors.Blue));
        var harbour = await Mix(folder, 1, "harbour.flac", "Harbour Session", SolidPng(SkiaSharp.SKColors.Lime));
        var rooftop = await Mix(folder, 0, "rooftop.flac", "Rooftop Set", null);
        var dub = await Mix(folder, 1, "dub-01.flac", "Untitled Dub", null);
        var library = LibraryAt(root);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();
        var before = await LooseRows(root);
        var folderAlbum = await AlbumIdOf(rooftop);

        await Tag(dub, "", "Invented DJ", "", "Harbour Dub", null);
        var saved = new List<string>();
        var groups = services.DirectoryScanner.ScanLibrary(library, false);
        await foreach (var indexEvent in services.IndexerService.IndexDirectoryGroups(groups, library, CancellationToken.None))
            saved.Add(indexEvent.FilePath);
        await services.IndexerService.FinalizeIndexing(library, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal([dub], saved);
        var after = await LooseRows(root);
        Assert.Equal(before.Where(r => r.Path != dub), after.Where(r => r.Path != dub));
        Assert.Equal("Harbour Dub", after.Single(r => r.Path == dub).Title);
        Assert.Equal(folderAlbum, await AlbumIdOf(dub));
        Assert.True(IsBlue(await ArtworkColourOf(await AlbumIdOf(night))));
        Assert.True(IsGreen(await ArtworkColourOf(await AlbumIdOf(harbour))));
        Assert.Null(await ArtworkColourOf(folderAlbum));
        await AssertNoOrphans();
    }

    private record LooseRow(string Path, Guid TrackId, Guid AlbumId, string Title, DateTime TrackSaved, DateTime FileSaved);

    private async Task<List<LooseRow>> LooseRows(string root) =>
        await TestDatabase.Context.Tracks.AsNoTracking()
            .Where(t => t.AudioFile.FilePath.StartsWith(root))
            .OrderBy(t => t.AudioFile.FilePath)
            .Select(t => new LooseRow(t.AudioFile.FilePath, t.Id, t.AlbumId, t.Title, t.UpdatedAt, t.AudioFile.UpdatedAt))
            .ToListAsync();

    [Fact]
    public void SamePicture_MatchesTheSavedCopy_NotAnotherPicture()
    {
        var saved = Path.Combine(NewLibraryFolder(), "saved.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
        var blue = SolidPng(SkiaSharp.SKColors.Blue);
        ArtworkImage.SaveAsJpeg(blue, saved);
        Assert.True(ArtworkImage.SamePicture(saved, blue));
        Assert.False(ArtworkImage.SamePicture(saved, SolidPng(SkiaSharp.SKColors.Lime)));
        Assert.False(ArtworkImage.SamePicture(saved, CutPicture()));
    }
}
