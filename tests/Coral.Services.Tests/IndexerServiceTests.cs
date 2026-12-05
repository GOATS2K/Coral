using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Events;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

internal class IndexerServices
{
    public TestDatabase TestDatabase { get; set; } = null!;
    public IIndexerService IndexerService { get; set; } = null!;
    public IDirectoryScanner DirectoryScanner { get; set; } = null!;
}

public class IndexerServiceTests(DatabaseFixture fixture)
    : TransactionTestBase(fixture)
{
    private IndexerServices CreateServices()
    {
        var testDatabase = TestDatabase;
        var searchService = new SearchService(testDatabase.Context, Substitute.For<IFavoritedMappingHelper>());
        var artworkService = new ArtworkService(testDatabase.Context,
            Substitute.For<ILogger<ArtworkService>>());
        var eventEmitter = new MusicLibraryRegisteredEventEmitter();

        var indexerService = new IndexerService(
            testDatabase.Context,
            searchService,
            Substitute.For<ILogger<IndexerService>>(),
            artworkService,
            Substitute.For<IEmbeddingService>());

        var directoryScanner = new DirectoryScanner(
            testDatabase.Context,
            Substitute.For<ILogger<DirectoryScanner>>());

        return new IndexerServices()
        {
            TestDatabase = testDatabase,
            IndexerService = indexerService,
            DirectoryScanner = directoryScanner
        };
    }

    private async Task ScanLibrary(IndexerServices services, MusicLibrary library, bool incremental = false)
    {
        // Save library to database if it hasn't been saved yet
        if (library.Id == Guid.Empty)
        {
            library.Id = Guid.NewGuid();
            library.AudioFiles = new List<AudioFile>();
            library.CreatedAt = DateTime.UtcNow;
            library.UpdatedAt = DateTime.UtcNow;
            library.LastScan = DateTime.MinValue;
            TestDatabase.Context.MusicLibraries.Add(library);
            await TestDatabase.Context.SaveChangesAsync();
        }

        var directoryGroups = services.DirectoryScanner.ScanLibrary(library, incremental);
        var tracks = services.IndexerService.IndexDirectoryGroups(directoryGroups, library, CancellationToken.None);

        await foreach (var track in tracks)
        {
            // Just consume the stream
        }

        await services.IndexerService.FinalizeIndexing(library, CancellationToken.None);
    }

    [Fact]
    public void EnsureTestFilesExist()
    {
        var contentDir = new DirectoryInfo(TestDataRepository.ContentDirectory);
        var testAlbums = contentDir.EnumerateDirectories("*", SearchOption.TopDirectoryOnly);
        Assert.True(contentDir.Exists);
        Assert.NotEmpty(testAlbums);
    }

    [Fact]
    public async Task ReadDirectory_MixedAlbums_CreatesTwoAlbums()
    {
        var services = CreateServices();

        await ScanLibrary(services, TestDataRepository.MixedAlbumTags);

        var jupiter = await services.TestDatabase.Context.ArtistsWithRoles.Include(a => a.Albums)
            .FirstAsync(a => a.Artist.Name == "Jupiter" && a.Role == ArtistRole.Main);
        var neptune = await services.TestDatabase.Context.ArtistsWithRoles.Include(a => a.Albums)
            .FirstAsync(a => a.Artist.Name == "Neptune" && a.Role == ArtistRole.Main);

        Assert.NotEmpty(jupiter.Albums);
        Assert.NotEmpty(neptune.Albums);

        Assert.Single(jupiter.Albums);
        Assert.Single(neptune.Albums);
    }

    [Fact]
    public async Task ReadDirectory_NeptuneDiscovery_IndexesEmbeddedArtwork()
    {
        var services = CreateServices();

        await ScanLibrary(services, TestDataRepository.NeptuneDiscovery);

        var album = await services.TestDatabase.Context.Albums.Include(a => a.Artwork)
            .FirstOrDefaultAsync(a => a.Name == "Discovery");
        Assert.NotNull(album);
        Assert.NotNull(album.Artwork);

        var originalArtwork = album.Artwork.Paths.FirstOrDefault(p => p.Size == ArtworkSize.Original);
        Assert.Equal(480, originalArtwork?.Height);
        Assert.Equal(480, originalArtwork?.Width);
        Assert.Equal(3, album.Artwork.Paths.Count);
    }

    [Fact]
    public async Task ReadDirectory_JupiterMoons_CreatesValidMetadata()
    {
        var services = CreateServices();

        await ScanLibrary(services, TestDataRepository.JupiterMoons);

        var jupiter = services.TestDatabase.Context.Artists.Where(a => a.Name == "Jupiter").ToList();
        var moonsAlbum = services.TestDatabase.Context.Albums
            .Include(a => a.Tracks)
            .ThenInclude(a => a.Genre)
            .Include(a => a.Artists)
            .FirstOrDefault(a => a.Name == "Moons");
        Assert.NotNull(moonsAlbum);

        Assert.Single(jupiter);
        Assert.Equal(3, moonsAlbum.Tracks.Count);

        var metisTrack = moonsAlbum.Tracks.Single(t => t.Title == "Metis");
        Assert.Equal(1, metisTrack.TrackNumber);
        Assert.Equal("Noise", metisTrack.Genre?.Name);
        Assert.Equal("this has a comment", metisTrack.Comment);
    }

    [Fact]
    public async Task ReadDirectory_MissingMetadata_IndexesOK()
    {
        var services = CreateServices();
        var directoryName =
            new DirectoryInfo(TestDataRepository.GetTestFolder("Mars - Moons - FLAC [missing metadata]")).Name;

        await ScanLibrary(services, TestDataRepository.MarsMissingMetadata);

        var marsArtist = await services.TestDatabase.Context.Artists.FirstOrDefaultAsync(a => a.Name == "Mars");
        var unknownArtist = await services.TestDatabase.Context.Artists.FirstOrDefaultAsync(a => a.Name == "Unknown Artist");

        var albumList = await services.TestDatabase.Context.Albums
            .Include(a => a.Tracks)
            .ThenInclude(a => a.Genre)
            .Include(a => a.Artists)
            .Where(a => a.Name == directoryName).ToListAsync();

        Assert.Single(albumList);
        var album = albumList.Single();
        Assert.Equal(2, album.Tracks.Count());

        Assert.NotNull(albumList);
        Assert.NotNull(marsArtist);
        Assert.NotNull(unknownArtist);
    }

    [Fact]
    public async Task ReadDirectory_VariousArtistRelease_AttachesBothArtistsToAlbum()
    {
        var services = CreateServices();

        await ScanLibrary(services, TestDataRepository.NeptuneSaturnRings);

        var ringsAlbum = services.TestDatabase.Context.Albums.Include(a => a.Tracks).ThenInclude(track => track.Artists)
            .Include(a => a.Artists)
            .ThenInclude(a => a.Artist).First(a => a.Name == "Rings");
        var saturn = ringsAlbum.Artists.First(a => a.Artist.Name == "Saturn");
        var neptune = ringsAlbum.Artists.First(a => a.Artist.Name == "Neptune");

        var track = ringsAlbum.Tracks.First(t => t.Title == "We Got Rings");

        Assert.NotNull(track);
        Assert.Equal(2, track.Artists.Count());

        Assert.NotNull(ringsAlbum);
        Assert.NotNull(saturn);
        Assert.NotNull(neptune);
    }

    [Fact]
    public async Task ReadDirectory_MarsWhoDiscoveredMe_ParsesArtistsCorrectly()
    {
        var services = CreateServices();

        await ScanLibrary(services, TestDataRepository.MarsWhoDiscoveredMe);

        var album = await services.TestDatabase.Context.Albums
            .Include(a => a.Tracks)
            .ThenInclude(a => a.Artists)
            .ThenInclude(a => a.Artist)
            .Include(a => a.Artists)
            .FirstAsync(a => a.Name == "Who Discovered Me?");
        var track = album.Tracks.First();

        Assert.NotNull(track);
        Assert.Equal(3, track.Artists.Count);

        var mars = track.Artists.First(a => a.Artist.Name == "Mars");
        var copernicus = track.Artists.First(a => a.Artist.Name == "Copernicus");
        var nasa = track.Artists.First(a => a.Artist.Name == "NASA");

        Assert.Equal(ArtistRole.Main, mars.Role);
        Assert.Equal(ArtistRole.Guest, copernicus.Role);
        Assert.Equal(ArtistRole.Remixer, nasa.Role);
    }

    [Fact]
    public async Task ScanLibrary_ModifyTagsBeforeRescan_PicksUpMetadataChange()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)));

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        await ScanLibrary(services, library);

        var indexedTrack = services.TestDatabase.Context.Tracks
            .Include(t => t.AudioFile)
            .Include(t => t.Album)
            .FirstOrDefault(t => t.Title == "Gallileo" && t.AudioFile.Library.Id == library.Id);
        Assert.NotNull(indexedTrack);

        var originalAlbumName = indexedTrack.Album.Name;
        var originalTrackId = indexedTrack.Id;

        var track = new ATL.Track(indexedTrack.AudioFile.FilePath);
        track.Title = "Modified";
        await track.SaveAsync();

        await ScanLibrary(services, library);

        var updatedTrack =
            await services.TestDatabase.Context.Tracks.FirstOrDefaultAsync(t =>
                t.Title == "Modified" && t.Album.Name == originalAlbumName);
        Assert.NotNull(updatedTrack);
        Assert.Equal(originalTrackId, updatedTrack.Id);
    }

    [Fact]
    public async Task ScanLibrary_StoresCodec_AndRefreshesItWhenTheFileChanges()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)));

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();
        await ScanLibrary(services, library);

        var audioFile = services.TestDatabase.Context.AudioFiles
            .First(af => af.Library.Id == library.Id);
        Assert.Equal("flac", audioFile.Codec);
        // a stale value, as if the file had been replaced with another format
        audioFile.Codec = "mp3";
        await services.TestDatabase.Context.SaveChangesAsync();

        var atlTrack = new ATL.Track(audioFile.FilePath);
        atlTrack.Title = "Re-encoded";
        await atlTrack.SaveAsync();
        await ScanLibrary(services, library);

        var rescanned = await services.TestDatabase.Context.AudioFiles
            .AsNoTracking()
            .FirstAsync(af => af.Id == audioFile.Id);
        Assert.Equal("flac", rescanned.Codec);
    }

    [Fact]
    public async Task AudioFormatBackfill_FillsCodecAndFormat_ForFilesIndexedWithoutThem()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)));

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();
        await ScanLibrary(services, library);

        // as an older indexer left it: no codec, and a format without bit depth
        var context = services.TestDatabase.Context;
        var stale = new AudioMetadata { Id = Guid.NewGuid(), Codec = "FLAC", Bitrate = 1, SampleRate = 1, CreatedAt = DateTime.UtcNow };
        context.AudioMetadata.Add(stale);
        var files = await context.AudioFiles.Where(af => af.Library.Id == library.Id).ToListAsync();
        foreach (var file in files)
        {
            file.Codec = null;
            file.AudioMetadataId = stale.Id;
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var backfill = new AudioFormatBackfill(context, Substitute.For<ILogger<AudioFormatBackfill>>());
        var filled = await backfill.Run(CancellationToken.None);
        var again = await backfill.Run(CancellationToken.None);

        Assert.Equal(files.Count, filled);
        Assert.Equal(0, again);
        var refreshed = await context.AudioFiles.AsNoTracking()
            .Include(af => af.AudioMetadata)
            .Where(af => af.Library.Id == library.Id)
            .ToListAsync();
        Assert.All(refreshed, af =>
        {
            Assert.Equal("flac", af.Codec);
            Assert.NotEqual(stale.Id, af.AudioMetadataId);
            Assert.NotNull(af.AudioMetadata.BitDepth);
            Assert.True(af.AudioMetadata.SampleRate >= 44100);
        });
    }

    [Fact]
    public async Task ScanLibrary_RecordsWhenTheLibraryWasScanned()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)));

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();
        var before = DateTime.UtcNow;

        await ScanLibrary(services, library);

        var stored = await services.TestDatabase.Context.MusicLibraries.AsNoTracking()
            .FirstAsync(l => l.Id == library.Id);
        Assert.True(stored.LastScan >= before.AddSeconds(-1), $"LastScan was {stored.LastScan:O}");
    }

    private ILibraryService CreateLibraryService() => new LibraryService(
        TestDatabase.Context,
        TestDatabase.Mapper,
        new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(),
        Substitute.For<IEmbeddingService>(),
        Substitute.For<IArtworkMappingHelper>(),
        Substitute.For<IFavoritedMappingHelper>());

    /// <summary>A copy of the Discovery album, every track tagged with this artist and album artist.</summary>
    private async Task<MusicLibrary> CreateTaggedLibrary(IndexerServices services, string artist, string albumArtist)
    {
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        var albumFolder = Path.Combine(testFolder.FullName, Path.GetFileName(discovery));
        CopyDirectory(discovery, albumFolder, recursive: true);
        var first = true;
        foreach (var file in Directory.GetFiles(albumFolder).Where(f => f.EndsWith(".flac") || f.EndsWith(".mp3")).Order())
        {
            var atlTrack = new ATL.Track(file);
            atlTrack.Artist = artist;
            atlTrack.AlbumArtist = albumArtist;
            if (first)
            {
                atlTrack.Title = "Opener (feat. Mid) (Beta Remix)";
                first = false;
            }
            await atlTrack.SaveAsync();
        }

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();
        return library;
    }

    private async Task<AlbumDto> AlbumOf(MusicLibrary library)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        var albumId = await TestDatabase.Context.Tracks
            .Where(t => t.AudioFile.LibraryId == library.Id)
            .Select(t => t.AlbumId)
            .FirstAsync();
        return (await CreateLibraryService().GetAlbum(albumId))!;
    }

    [Fact]
    public async Task ScanLibrary_KeepsTheOrderOfTheArtistTags_AndStoresTheTags()
    {
        var services = CreateServices();
        var library = await CreateTaggedLibrary(services, "Zed & Alpha", "Zed & Alpha");

        await ScanLibrary(services, library);

        var album = await AlbumOf(library);
        Assert.Equal(["Zed", "Alpha"], album.Artists.Select(a => a.Name));
        var opener = album.Tracks.Single(t => t.Title.StartsWith("Opener"));
        Assert.Equal(["Zed", "Alpha", "Mid", "Beta"], opener.Artists.Select(a => a.Name));
        Assert.All(album.Tracks.Where(t => t != opener),
            t => Assert.Equal(["Zed", "Alpha"], t.Artists.Select(a => a.Name)));

        var stored = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == album.Id);
        Assert.Equal("Zed & Alpha", stored.AlbumArtistTag);
        Assert.All(await TestDatabase.Context.Tracks.AsNoTracking().Where(t => t.AlbumId == album.Id).ToListAsync(),
            t => Assert.Equal("Zed & Alpha", t.ArtistTag));
    }

    [Fact]
    public async Task ScanLibrary_ArtistTagReordered_UpdatesTheTrackOrder()
    {
        var services = CreateServices();
        var library = await CreateTaggedLibrary(services, "Zed & Alpha", "Zed & Alpha");
        await ScanLibrary(services, library);

        foreach (var file in Directory.GetFiles(library.LibraryPath, "*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".flac") || f.EndsWith(".mp3")))
        {
            var atlTrack = new ATL.Track(file);
            atlTrack.Artist = "Alpha & Zed";
            await atlTrack.SaveAsync();
        }
        await ScanLibrary(services, library);

        var album = await AlbumOf(library);
        Assert.All(album.Tracks.Where(t => !t.Title.StartsWith("Opener")),
            t => Assert.Equal(["Alpha", "Zed"], t.Artists.Select(a => a.Name)));
    }

    [Fact]
    public async Task ArtistOrderBackfill_OrdersCreditsOfLibrariesIndexedWithoutAnOrder()
    {
        var services = CreateServices();
        var library = await CreateTaggedLibrary(services, "Zed & Alpha", "Zed & Alpha");
        await ScanLibrary(services, library);
        var albumId = (await AlbumOf(library)).Id;

        // As an older library: no tags stored, and an order that contradicts the tags
        var context = TestDatabase.Context;
        await context.Tracks.Where(t => t.AlbumId == albumId)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.ArtistTag, (string?)null));
        await context.Albums.Where(a => a.Id == albumId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.AlbumArtistTag, (string?)null));
        foreach (var link in await context.Set<TrackArtist>().Include(l => l.ArtistWithRole.Artist)
                     .Where(l => l.Track.AlbumId == albumId).ToListAsync())
        {
            link.AppearanceOrder = link.ArtistWithRole.Artist.Name == "Alpha" ? 0 : 1;
        }
        foreach (var link in await context.Set<AlbumArtist>().Include(l => l.ArtistWithRole.Artist)
                     .Where(l => l.AlbumsId == albumId).ToListAsync())
        {
            link.AppearanceOrder = link.ArtistWithRole.Artist.Name == "Alpha" ? 0 : 1;
        }
        await context.SaveChangesAsync();
        Assert.Equal(["Alpha", "Zed"], (await AlbumOf(library)).Artists.Select(a => a.Name));

        var read = await new ArtistOrderBackfill(context, Substitute.For<ILogger<ArtistOrderBackfill>>())
            .Run(CancellationToken.None);

        var album = await AlbumOf(library);
        Assert.Equal(album.Tracks.Count, read);
        Assert.Equal(["Zed", "Alpha"], album.Artists.Select(a => a.Name));
        Assert.Equal(["Zed", "Alpha", "Mid", "Beta"],
            album.Tracks.Single(t => t.Title.StartsWith("Opener")).Artists.Select(a => a.Name));
        var stored = await context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId);
        Assert.Equal("Zed & Alpha", stored.AlbumArtistTag);

        // Nothing left to read
        Assert.Equal(0, await new ArtistOrderBackfill(context, Substitute.For<ILogger<ArtistOrderBackfill>>())
            .Run(CancellationToken.None));
    }

    [Fact]
    public async Task ScanLibrary_ModifyAlbumAndGenreTagsBeforeRescan_PicksUpChanges()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)), recursive: true);

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        await ScanLibrary(services, library);

        var indexedTracks = await services.TestDatabase.Context.Tracks
            .Include(t => t.AudioFile)
            .Include(t => t.Album)
            .Include(t => t.Genre)
            .Where(t => t.AudioFile.Library.Id == library.Id)
            .ToListAsync();
        Assert.NotEmpty(indexedTracks);

        var originalAlbumName = indexedTracks.First().Album.Name;

        // Modify ALL tracks in the album - only then should the old album be deleted
        foreach (var track in indexedTracks)
        {
            var atlTrack = new ATL.Track(track.AudioFile.FilePath);
            atlTrack.Album = "Modified Album Name";
            atlTrack.Genre = "Modified Genre";
            await atlTrack.SaveAsync();
        }

        await ScanLibrary(services, library);

        services.TestDatabase.Context.ChangeTracker.Clear();

        var updatedTracks = await services.TestDatabase.Context.Tracks
            .Include(t => t.Album)
            .Include(t => t.Genre)
            .Where(t => t.AudioFile.Library.Id == library.Id)
            .ToListAsync();
        Assert.NotEmpty(updatedTracks);

        // All tracks should now have the modified album and genre
        Assert.All(updatedTracks, track =>
        {
            Assert.Equal("Modified Album Name", track.Album.Name);
            Assert.Equal("Modified Genre", track.Genre?.Name);
        });

        // Old album should be deleted since all tracks moved to new album
        var oldAlbum = await services.TestDatabase.Context.Albums
            .FirstOrDefaultAsync(a => a.Name == originalAlbumName);
        Assert.Null(oldAlbum);
    }

    [Fact]
    public async Task ScanLibrary_ModifyArtistTagsBeforeRescan_PicksUpChanges()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)), recursive: true);

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        await ScanLibrary(services, library);

        var indexedTracks = await services.TestDatabase.Context.Tracks
            .Include(t => t.AudioFile)
            .Include(t => t.Artists)
            .ThenInclude(a => a.Artist)
            .Where(t => t.AudioFile.Library.Id == library.Id)
            .ToListAsync();
        Assert.NotEmpty(indexedTracks);

        var originalArtistName = indexedTracks.First().Artists.First().Artist.Name;

        // Modify ALL tracks' artist tags
        foreach (var track in indexedTracks)
        {
            var atlTrack = new ATL.Track(track.AudioFile.FilePath);
            atlTrack.Artist = "Modified Artist Name";
            await atlTrack.SaveAsync();
        }

        await ScanLibrary(services, library);

        services.TestDatabase.Context.ChangeTracker.Clear();

        var updatedTracks = await services.TestDatabase.Context.Tracks
            .Include(t => t.Artists)
            .ThenInclude(a => a.Artist)
            .Where(t => t.AudioFile.Library.Id == library.Id)
            .ToListAsync();
        Assert.NotEmpty(updatedTracks);

        // All tracks should now have the modified artist
        Assert.All(updatedTracks, track =>
        {
            Assert.Single(track.Artists);
            Assert.Equal("Modified Artist Name", track.Artists.First().Artist.Name);
        });

        // Old artist should be deleted since all tracks moved to new artist
        var oldArtist = await services.TestDatabase.Context.Artists
            .FirstOrDefaultAsync(a => a.Name == originalArtistName);
        Assert.Null(oldArtist);
    }

    [Fact]
    public async Task ScanLibrary_RenameBeforeRescan_ChangesFilePathOfTrack()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)));

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        await ScanLibrary(services, library);

        var indexedTrack = services.TestDatabase.Context.Tracks.Include(t => t.AudioFile)
            .FirstOrDefault(t => t.Title == "Gallileo" && t.AudioFile.Library.Id == library.Id);
        Assert.NotNull(indexedTrack);

        var destinationFileName = Path.Combine(Directory.GetParent(indexedTrack.AudioFile.FilePath)!.FullName,
            "renamed-file.flac");
        File.Move(indexedTrack.AudioFile.FilePath, destinationFileName);

        await ScanLibrary(services, library);

        var updatedTrack = services.TestDatabase.Context.Tracks.Include(t => t.AudioFile)
            .FirstOrDefault(t => t.Title == "Gallileo" && t.AudioFile.Library.Id == library.Id);
        var oldTrack =
            services.TestDatabase.Context.Tracks.FirstOrDefault(f => f.AudioFile.FilePath == indexedTrack.AudioFile.FilePath);
        var oldFile =
            services.TestDatabase.Context.AudioFiles.FirstOrDefault(f => f.FilePath == indexedTrack.AudioFile.FilePath);
        Assert.Null(oldTrack);
        Assert.Null(oldFile);
        Assert.NotNull(updatedTrack);
        Assert.Equal(destinationFileName, updatedTrack.AudioFile.FilePath);
    }

    [Fact]
    public async Task ScanLibrary_UpdateMultipleTracksWithSharedArtists_ShouldNotThrowTrackingConflict()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var discovery = TestDataRepository.NeptuneDiscovery.LibraryPath;
        CopyDirectory(discovery, Path.Combine(testFolder.FullName, Path.GetFileName(discovery)), recursive: true);

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        // Initial scan
        await ScanLibrary(services, library);

        var indexedTracks = await services.TestDatabase.Context.Tracks
            .Include(t => t.AudioFile)
            .Include(t => t.Album)
            .Include(t => t.Artists)
            .ThenInclude(a => a.Artist)
            .Where(t => t.AudioFile.Library.Id == library.Id)
            .ToListAsync();
        Assert.NotEmpty(indexedTracks);
        Assert.Equal(2, indexedTracks.Count);

        var originalAlbumName = indexedTracks.First().Album.Name;
        var originalAlbumId = indexedTracks.First().Album.Id;

        // Verify both tracks share the same artist (Neptune)
        var allArtists = indexedTracks.SelectMany(t => t.Artists).Select(a => a.Artist.Name).Distinct().ToList();
        Assert.Single(allArtists);
        Assert.Equal("Neptune", allArtists.First());

        // Modify BOTH tracks' album AND artist tags
        // This simulates the user's scenario: changing metadata on both tracks
        // The key is that both tracks will have THE SAME artist after modification
        // which causes them to share the same ArtistWithRole entities from the bulk cache
        var firstTrack = new ATL.Track(indexedTracks[0].AudioFile.FilePath);
        firstTrack.Album = "Modified Album Name";
        firstTrack.Title = "Modified Title";
        firstTrack.Artist = "Neptune & Saturn"; // Add a second artist
        await firstTrack.SaveAsync();

        var secondTrack = new ATL.Track(indexedTracks[1].AudioFile.FilePath);
        secondTrack.Album = "Modified Album Name";
        secondTrack.Artist = "Neptune & Saturn"; // Same artists as first track
        await secondTrack.SaveAsync();

        // This should NOT throw an entity tracking conflict
        // The bug occurs because both tracks share the same ArtistWithRole entities
        // and UpdateTrackBulk tries to attach them to both tracks sequentially
        await ScanLibrary(services, library);

        services.TestDatabase.Context.ChangeTracker.Clear();

        var updatedTracks = await services.TestDatabase.Context.Tracks
            .Include(t => t.Album)
            .Include(t => t.Artists)
            .ThenInclude(a => a.Artist)
            .Where(t => t.AudioFile.Library.Id == library.Id)
            .ToListAsync();
        Assert.NotEmpty(updatedTracks);

        // All tracks should now have the modified album
        Assert.All(updatedTracks, track =>
        {
            Assert.Equal("Modified Album Name", track.Album.Name);
        });

        // First track should have modified title
        var modifiedTrack = updatedTracks.FirstOrDefault(t => t.Title == "Modified Title");
        Assert.NotNull(modifiedTrack);

        // Artists should still be correctly associated (both Neptune and Saturn)
        Assert.All(updatedTracks, track =>
        {
            Assert.Equal(2, track.Artists.Count);
            var artistNames = track.Artists.Select(a => a.Artist.Name).OrderBy(n => n).ToList();
            Assert.Contains("Neptune", artistNames);
            Assert.Contains("Saturn", artistNames);
        });

        // The original album should still exist but with updated metadata
        // (not deleted and recreated, which preserves artwork)
        var updatedAlbum = await services.TestDatabase.Context.Albums
            .FirstOrDefaultAsync(a => a.Id == originalAlbumId);
        Assert.NotNull(updatedAlbum);
        Assert.Equal("Modified Album Name", updatedAlbum.Name);
    }

    static void CopyDirectory(string sourceDir, string destinationDir, bool recursive = false)
    {
        var dir = new DirectoryInfo(sourceDir);

        if (!dir.Exists)
            throw new DirectoryNotFoundException($"Source directory not found: {dir.FullName}");

        DirectoryInfo[] dirs = dir.GetDirectories();

        Directory.CreateDirectory(destinationDir);

        foreach (FileInfo file in dir.GetFiles())
        {
            string targetFilePath = Path.Combine(destinationDir, file.Name);
            file.CopyTo(targetFilePath);
        }

        if (recursive)
        {
            foreach (DirectoryInfo subDir in dirs)
            {
                string newDestinationDir = Path.Combine(destinationDir, subDir.Name);
                CopyDirectory(subDir.FullName, newDestinationDir, true);
            }
        }
    }

    // Genres

    private static async Task SetGenreTags(MusicLibrary library, Func<int, string> genreOfTrack)
    {
        var files = Directory.GetFiles(library.LibraryPath, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".flac") || f.EndsWith(".mp3"))
            .Order()
            .ToList();
        for (var i = 0; i < files.Count; i++)
        {
            var atlTrack = new ATL.Track(files[i]);
            atlTrack.Genre = genreOfTrack(i);
            await atlTrack.SaveAsync();
        }
    }

    [Fact]
    public async Task ScanLibrary_SetsSortIndex_ByTrackNumber_ElseFileOrder()
    {
        var services = CreateServices();
        var library = await CreateTaggedLibrary(services, "Zed", "Zed");
        var files = Directory.GetFiles(library.LibraryPath, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".flac") || f.EndsWith(".mp3"))
            .Order(NaturalStringComparer.Instance)
            .ToList();
        Assert.Equal(2, files.Count);
        // The first file is track 5; the second has no number, so it is track 2 by its place in the folder
        await new ATL.Track(files[0]) { DiscNumber = 1, TrackNumber = 5 }.SaveAsync();
        await new ATL.Track(files[1]) { DiscNumber = 1, TrackNumber = 0 }.SaveAsync();

        await ScanLibrary(services, library);

        var tracks = await TestDatabase.Context.Tracks
            .Where(t => t.AudioFile.FilePath.StartsWith(library.LibraryPath))
            .OrderBy(t => t.SortIndex)
            .Select(t => new { t.AudioFile.FilePath, t.SortIndex, t.TrackNumber })
            .ToListAsync();
        Assert.Equal([files[1], files[0]], tracks.Select(t => t.FilePath));
        Assert.Equal([0, 1], tracks.Select(t => t.SortIndex));
        Assert.Equal(0, tracks[0].TrackNumber);   // the API still serves 0
    }

    /// <summary>A solid-colour PNG, to tell pictures apart by colour.</summary>
    private static byte[] SolidPng(SixLabors.ImageSharp.Color colour)
    {
        using var image = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(40, 40, colour);
        using var stream = new MemoryStream();
        SixLabors.ImageSharp.ImageExtensions.SaveAsPng(image, stream);
        return stream.ToArray();
    }

    private static async Task Tag(string file, string album, string artist, byte[]? picture)
    {
        var track = new ATL.Track(file) { Album = album, Artist = artist, AlbumArtist = "", TrackTotal = 0, DiscTotal = 0 };
        track.EmbeddedPictures.Clear();
        if (picture != null)
            track.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(picture, ATL.PictureInfo.PIC_TYPE.Front));
        await track.SaveAsync();
    }

    /// <summary>The colour in the middle of the album's original-size artwork, or null when it has none.</summary>
    private async Task<SixLabors.ImageSharp.PixelFormats.Rgba32?> ArtworkColour(MusicLibrary library, string albumName)
    {
        var albumId = await TestDatabase.Context.Tracks
            .Where(t => t.AudioFile.FilePath.StartsWith(library.LibraryPath) && t.Album.Name == albumName)
            .Select(t => t.AlbumId)
            .FirstAsync();
        var artwork = await TestDatabase.Context.Artworks.AsNoTracking().FirstOrDefaultAsync(a => a.AlbumId == albumId);
        if (artwork == null)
            return null;
        var original = artwork.GetPath(ArtworkSize.Original)!;
        Assert.StartsWith(Coral.Configuration.ApplicationConfiguration.AppData, original);   // a copy, not the music folder's file
        using var image = await SixLabors.ImageSharp.Image.LoadAsync<SixLabors.ImageSharp.PixelFormats.Rgba32>(original);
        return image[image.Width / 2, image.Height / 2];
    }

    [Fact]
    public async Task ScanLibrary_MixedFolder_EachAlbumKeepsItsOwnEmbeddedArt_NotTheStrayFolderImage()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var downloads = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Downloads")).FullName;
        var source = Directory.GetFiles(TestDataRepository.NeptuneDiscovery.LibraryPath, "*.flac").Order().ToList();
        string Copy(int i, string name)
        {
            var copy = Path.Combine(downloads, name);
            File.Copy(source[i % source.Count], copy);
            return copy;
        }
        await Tag(Copy(0, "a1.flac"), "Alpha EP", "A", SolidPng(SixLabors.ImageSharp.Color.Red));
        await Tag(Copy(1, "a2.flac"), "Alpha EP", "A", null);
        await Tag(Copy(0, "b.flac"), "Beta Single", "B", SolidPng(SixLabors.ImageSharp.Color.Blue));
        await Tag(Copy(1, "c.flac"), "Gamma", "C", null);
        await File.WriteAllBytesAsync(Path.Combine(downloads, "cover.jpg"), SolidPng(SixLabors.ImageSharp.Color.Yellow));
        var library = new MusicLibrary { LibraryPath = testFolder.FullName, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);

        var alpha = await ArtworkColour(library, "Alpha EP");
        Assert.True(alpha is { R: > 200, G: < 50, B: < 50 }, $"Alpha EP: {alpha}");
        var beta = await ArtworkColour(library, "Beta Single");
        Assert.True(beta is { B: > 200, R: < 50, G: < 50 }, $"Beta Single: {beta}");
        Assert.Null(await ArtworkColour(library, "Gamma"));   // no art of its own, and the folder isn't its album
    }

    [Fact]
    public async Task ArtworkRepair_GivesBackTheTracksOwnArt_WhereTheOldPickUsedTheStrayFolderImage()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var downloads = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Downloads")).FullName;
        var source = Directory.GetFiles(TestDataRepository.NeptuneDiscovery.LibraryPath, "*.flac").Order().ToList();
        var red = Path.Combine(downloads, "a.flac");
        var plain = Path.Combine(downloads, "c.flac");
        File.Copy(source[0], red);
        File.Copy(source[1], plain);
        await Tag(red, "Alpha EP", "A", SolidPng(SixLabors.ImageSharp.Color.Red));
        await Tag(plain, "Gamma", "C", null);
        var cover = Path.Combine(downloads, "cover.jpg");
        await File.WriteAllBytesAsync(cover, SolidPng(SixLabors.ImageSharp.Color.Yellow));
        var library = new MusicLibrary { LibraryPath = testFolder.FullName, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);

        // What the old indexer stored: both albums on the folder's cover.jpg, original size pointing at it
        var context = TestDatabase.Context;
        var artworkService = new ArtworkService(context, Substitute.For<ILogger<ArtworkService>>());
        var albumIds = await context.Tracks.Where(t => t.AudioFile.FilePath.StartsWith(downloads))
            .Select(t => t.AlbumId).Distinct().ToListAsync();
        await context.Artworks.Where(a => albumIds.Contains(a.AlbumId)).ExecuteDeleteAsync();
        context.Artworks.AddRange(await artworkService.ProcessArtworksParallel(albumIds.ToDictionary(id => id, _ => cover)));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var repair = new ArtworkRepair(context, artworkService, Substitute.For<ILogger<ArtworkRepair>>());
        Assert.Equal(2, await repair.Run(CancellationToken.None));

        var alpha = await ArtworkColour(library, "Alpha EP");
        Assert.True(alpha is { R: > 200, G: < 50, B: < 50 }, $"Alpha EP: {alpha}");
        Assert.Null(await ArtworkColour(library, "Gamma"));
        Assert.Equal(0, await repair.Run(CancellationToken.None));   // nothing left pointing into a music folder
    }

    [Fact]
    public async Task ScanLibrary_AlbumFolder_UsesACopyOfTheFolderImage_ThatOutlivesTheOriginal()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var albumFolder = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Delta")).FullName;
        foreach (var file in Directory.GetFiles(TestDataRepository.NeptuneDiscovery.LibraryPath, "*.flac"))
        {
            var copy = Path.Combine(albumFolder, Path.GetFileName(file));
            File.Copy(file, copy);
            await Tag(copy, "Delta", "D", null);
        }
        var cover = Path.Combine(albumFolder, "cover.jpg");
        await File.WriteAllBytesAsync(Path.Combine(albumFolder, "back.png"), SolidPng(SixLabors.ImageSharp.Color.Blue));
        await File.WriteAllBytesAsync(cover, SolidPng(SixLabors.ImageSharp.Color.Lime));
        var library = new MusicLibrary { LibraryPath = testFolder.FullName, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);
        File.Delete(cover);

        var delta = await ArtworkColour(library, "Delta");   // cover.jpg over back.png, and still there without it
        Assert.True(delta is { G: > 200, R: < 50, B: < 50 }, $"Delta: {delta}");
    }

    [Fact]
    public async Task ScanLibrary_SplitsGenreTags_InTagOrder()
    {
        var services = CreateServices();
        var library = await CreateTaggedLibrary(services, "Zed", "Zed");
        await SetGenreTags(library, i => i == 0 ? "Drum & Bass, 140 / Deep Dubstep;Grime " : "Drum & Bass ");

        await ScanLibrary(services, library);

        var album = await AlbumOf(library);
        var opener = album.Tracks.Single(t => t.Title.StartsWith("Opener"));
        Assert.Equal(["Drum & Bass", "140", "Deep Dubstep", "Grime"], opener.Genres.Select(g => g.Name));
        Assert.Equal("Drum & Bass", opener.Genre!.Name);
        Assert.All(album.Tracks.Where(t => t != opener), t => Assert.Equal(["Drum & Bass"], t.Genres.Select(g => g.Name)));
        // One genre per name: the untrimmed tag shares "Drum & Bass" with the split one
        Assert.Equal(["Drum & Bass", "140", "Deep Dubstep", "Grime"], album.Genres.Select(g => g.Name));
        Assert.Equal(1, await TestDatabase.Context.Genres.CountAsync(g => g.Name.StartsWith("Drum & Bass")));
    }

    [Fact]
    public async Task ScanLibrary_GenreTagChanged_ReplacesTheGenres_AndDropsUnusedOnes()
    {
        var services = CreateServices();
        var library = await CreateTaggedLibrary(services, "Zed", "Zed");
        await SetGenreTags(library, _ => "Zouk; Mambo");
        await ScanLibrary(services, library);

        await SetGenreTags(library, _ => "Mambo / Salsa");
        await ScanLibrary(services, library);

        var album = await AlbumOf(library);
        Assert.All(album.Tracks, t => Assert.Equal(["Mambo", "Salsa"], t.Genres.Select(g => g.Name)));
        Assert.All(album.Tracks, t => Assert.Equal("Mambo", t.Genre!.Name));
        Assert.False(await TestDatabase.Context.Genres.AnyAsync(g => g.Name == "Zouk"));
    }

    [Fact]
    public async Task GenreSplitBackfill_SplitsGenresOfLibrariesIndexedWhole()
    {
        var services = CreateServices();
        var library = await CreateTaggedLibrary(services, "Zed", "Zed");
        await SetGenreTags(library, _ => "Funk");
        await ScanLibrary(services, library);
        var albumId = (await AlbumOf(library)).Id;

        // As an older library: each track's whole tag as one genre, and no genre links
        var context = TestDatabase.Context;
        var whole = new Genre { Name = "Dancehall; Disco; Dub ", CreatedAt = DateTime.UtcNow };
        var untrimmed = new Genre { Name = "Funk ", CreatedAt = DateTime.UtcNow };
        context.Genres.AddRange(whole, untrimmed);
        await context.SaveChangesAsync();
        var trackIds = await context.Tracks.Where(t => t.AlbumId == albumId).OrderBy(t => t.Title).Select(t => t.Id).ToListAsync();
        await context.Set<TrackGenre>().Where(l => trackIds.Contains(l.TrackId)).ExecuteDeleteAsync();
        await context.Tracks.Where(t => t.Id == trackIds[0])
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.GenreId, whole.Id));
        await context.Tracks.Where(t => trackIds.Skip(1).Contains(t.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.GenreId, untrimmed.Id));
        context.ChangeTracker.Clear();

        var backfill = new GenreSplitBackfill(context, Substitute.For<ILogger<GenreSplitBackfill>>());
        var split = await backfill.Run();

        Assert.True(split >= trackIds.Count); // the fixture's own tracks get split too
        var album = await AlbumOf(library);
        var first = album.Tracks.Single(t => t.Id == trackIds[0]);
        Assert.Equal(["Dancehall", "Disco", "Dub"], first.Genres.Select(g => g.Name));
        Assert.Equal("Dancehall", first.Genre!.Name);
        Assert.All(album.Tracks.Where(t => t != first), t =>
        {
            Assert.Equal(["Funk"], t.Genres.Select(g => g.Name));
            Assert.Equal("Funk", t.Genre!.Name);
        });
        // The whole-tag genres are gone; "Funk" was reused, not duplicated
        Assert.False(await context.Genres.AnyAsync(g => g.Name == "Dancehall; Disco; Dub " || g.Name == "Funk "));
        Assert.Equal(1, await context.Genres.CountAsync(g => g.Name == "Funk"));
        Assert.Equal(0, await backfill.Run());
    }
}
