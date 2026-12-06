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

        // No album tag: one album named after the folder, whatever its tracks' artists
        Assert.Single(albumList);
        Assert.Equal(2, albumList.Single().Tracks.Count);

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
    public async Task ScanLibrary_Mp3GetsItsCodec_AndARescanKeepsKnownCodecsOfUnchangedFiles()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var album = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Codec Album"));
        var source = Directory.GetFiles(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, "*.flac").Order().First();
        async Task Make(string name, string seconds, params string[] args) => await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                "-t", seconds, "-metadata", "album=Codec Album", "-metadata", "artist=Codec Artist", .. args, "-y",
                Path.Combine(album.FullName, name)])
            .ExecuteAsync();
        await Make("01 mp3.mp3", "3", "-c:a", "libmp3lame", "-b:a", "128k");
        await Make("02 wav.wav", "3", "-c:a", "pcm_s24le");   // WAVE_FORMAT_EXTENSIBLE: ATL can't tell, ffprobe can

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        var context = services.TestDatabase.Context;
        context.MusicLibraries.Add(library);
        await context.SaveChangesAsync();
        await ScanLibrary(services, library);

        AudioFile FileNamed(string end) => context.AudioFiles.AsNoTracking()
            .Single(af => af.Library.Id == library.Id && af.FilePath.EndsWith(end));
        Assert.Equal("mp3", FileNamed(".mp3").Codec);
        Assert.Null(FileNamed(".wav").Codec);
        // As if ffprobe had answered on the WAV's first delivery
        var wavId = FileNamed(".wav").Id;
        await context.AudioFiles.Where(af => af.Id == wavId).ExecuteUpdateAsync(s => s.SetProperty(af => af.Codec, "pcm"));

        // A tag edit re-indexes the MP3; the WAV is re-read unchanged, as a regroup does
        var mp3 = new ATL.Track(FileNamed(".mp3").FilePath) { Title = "Retagged" };
        await mp3.SaveAsync();
        await context.AudioFiles.Where(af => af.Id == wavId)
            .ExecuteUpdateAsync(s => s.SetProperty(af => af.UpdatedAt, DateTime.MinValue));
        context.ChangeTracker.Clear();
        await ScanLibrary(services, library);

        Assert.Equal("mp3", FileNamed(".mp3").Codec);
        var mp3Id = FileNamed(".mp3").Id;
        Assert.Equal("Retagged", context.Tracks.AsNoTracking().Single(t => t.AudioFileId == mp3Id).Title);
        Assert.Equal("pcm", FileNamed(".wav").Codec);

        // The WAV replaced by other audio (another size): its codec is probed again
        await Make("02 wav.wav", "3", "-c:a", "pcm_s24le", "-ar", "22050");
        File.SetLastWriteTimeUtc(FileNamed(".wav").FilePath, DateTime.UtcNow.AddMinutes(1));
        context.ChangeTracker.Clear();
        await ScanLibrary(services, library);

        Assert.Null(FileNamed(".wav").Codec);
    }

    [Fact]
    public async Task ScanLibrary_FilesWithoutAudio_AreSkipped_ATruncatedOneIsKept()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var album = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Broken Files"));
        var source = Directory.GetFiles(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, "*.flac").Order().First();
        var good = Path.Combine(album.FullName, "04 truncated.mp3");
        await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0",
                "-c:a", "libmp3lame", "-b:a", "128k", "-y", good])
            .ExecuteAsync();
        var bytes = await File.ReadAllBytesAsync(good);
        await File.WriteAllBytesAsync(good, bytes[..(bytes.Length * 2 / 3)]);
        await File.WriteAllBytesAsync(Path.Combine(album.FullName, "01 zero bytes.mp3"), []);
        var random = new byte[64 * 1024];
        new Random(42).NextBytes(random);
        await File.WriteAllBytesAsync(Path.Combine(album.FullName, "02 random bytes.flac"), random);
        await File.WriteAllTextAsync(Path.Combine(album.FullName, "03 text.mp3"),
            string.Concat(Enumerable.Repeat("This is not audio. ", 2000)));

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();
        await ScanLibrary(services, library);

        var indexed = await services.TestDatabase.Context.AudioFiles.AsNoTracking()
            .Where(af => af.Library.Id == library.Id)
            .Select(af => Path.GetFileName(af.FilePath))
            .ToListAsync();
        Assert.Equal(["04 truncated.mp3"], indexed);

        // Skipped files are remembered: an unchanged library has nothing to read, until a junk file changes
        Assert.Equal(0, await services.DirectoryScanner.CountFiles(library));
        File.SetLastWriteTimeUtc(Path.Combine(album.FullName, "03 text.mp3"), DateTime.UtcNow.AddMinutes(5));
        Assert.Equal(1, await services.DirectoryScanner.CountFiles(library));
    }

    [Fact]
    public async Task ScanLibrary_UnreachableLibrary_IsSkipped_AndKeepsItsTracks()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        CopyDirectory(TestDataRepository.NeptuneDiscovery.LibraryPath,
            Path.Combine(testFolder.FullName, Path.GetFileName(TestDataRepository.NeptuneDiscovery.LibraryPath)));
        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();
        await ScanLibrary(services, library);
        var tracks = await services.TestDatabase.Context.AudioFiles.CountAsync(af => af.Library.Id == library.Id);
        Assert.True(tracks > 0);

        // The drive goes away: counting and scanning skip it without throwing, and nothing is removed
        var unplugged = testFolder.FullName + "-unplugged";
        Directory.Move(testFolder.FullName, unplugged);
        try
        {
            Assert.Equal(0, await services.DirectoryScanner.CountFiles(library));
            await ScanLibrary(services, library);
            Assert.Equal(tracks, await services.TestDatabase.Context.AudioFiles.CountAsync(af => af.Library.Id == library.Id));
        }
        finally
        {
            Directory.Move(unplugged, testFolder.FullName);
        }
    }

    [Fact]
    public async Task ScanLibrary_UntaggedFileInAOneReleaseFolder_JoinsThatRelease()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var release = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "2021 - Mixed Formats"));
        var mixes = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Mixes"));
        var source = Directory.GetFiles(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, "*.flac").Order().First();
        async Task Make(DirectoryInfo folder, string name, params string[] tags) => await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                .. tags.SelectMany(t => new[] { "-metadata", t }), "-c:a", "flac", "-y", Path.Combine(folder.FullName, name)])
            .ExecuteAsync();
        for (var i = 1; i <= 3; i++)
            await Make(release, $"0{i} - tagged.flac", "album=Mixed Formats", "album_artist=Mixed Artist",
                "artist=Mixed Artist", $"title=Tagged {i}", $"track={i}");
        await Make(release, "06 - Mixed wav.flac");
        // Not one release: one tagged mix among untagged files keeps today's split
        await Make(mixes, "01 tagged mix.flac", "album=Some Mix", "artist=DJ", "title=Some Mix");
        await Make(mixes, "02 untagged a.flac");
        await Make(mixes, "03 untagged b.flac");

        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();
        await ScanLibrary(services, library);

        var tracks = await services.TestDatabase.Context.Tracks.AsNoTracking()
            .Where(t => t.AudioFile.Library.Id == library.Id)
            .Select(t => new
            {
                File = t.AudioFile.FilePath,
                Album = t.Album.Name,
                Artists = t.Artists.Select(a => a.Artist.Name).ToList(),
            })
            .ToListAsync();
        var adopted = tracks.Single(t => t.File.EndsWith("06 - Mixed wav.flac"));
        Assert.Equal("Mixed Formats", adopted.Album);
        Assert.Equal(["Mixed Artist"], adopted.Artists);
        Assert.Single(tracks.Where(t => t.File.Contains("2021 - Mixed Formats")).Select(t => t.Album).Distinct());
        Assert.Equal(2, tracks.Where(t => t.File.Contains("Mixes")).Select(t => t.Album).Distinct().Count());
    }

    [Fact]
    public async Task ScanLibrary_TracksWithoutADate_JoinTheDatedRelease_AlsoWhenReadAgainAlone()
    {
        // Overseer QA (Linux): the flac/mp3 files carry date=2024, the others none; it made a 2024 album and a year-0 one
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var release = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Partly Dated Album"));
        var source = Directory.GetFiles(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, "*.flac").Order().First();
        async Task Make(string name, params string[] tags) => await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                "-t", "2", "-metadata", "album=Partly Dated", "-metadata", "artist=QA Artist",
                .. tags.SelectMany(t => new[] { "-metadata", t }), "-c:a", "flac", "-y", Path.Combine(release.FullName, name)])
            .ExecuteAsync();
        for (var i = 1; i <= 4; i++)
            await Make($"0{i} dated.flac", $"title=Dated {i}", $"track={i}", "date=2024");
        await Make("05 undated.flac", "title=Undated 5", "track=5");
        await Make("06 undated.flac", "title=Undated 6", "track=6");
        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        async Task<List<(string Name, int? Year, int Tracks)>> Albums() =>
            (await services.TestDatabase.Context.Albums.AsNoTracking()
                .Where(a => a.Name == "Partly Dated")
                .Select(a => new { a.Name, a.ReleaseYear, Tracks = a.Tracks.Count })
                .ToListAsync())
            .Select(a => (a.Name, a.ReleaseYear, a.Tracks)).ToList();

        await ScanLibrary(services, library);
        Assert.Equal([("Partly Dated", (int?)2024, 6)], await Albums());

        // Read again alone (a rescan reads changed files only): the stored dated tracks still count
        foreach (var undated in Directory.GetFiles(release.FullName, "*undated.flac"))
            File.SetLastWriteTimeUtc(undated, DateTime.UtcNow.AddMinutes(5));
        services.TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(services, library);
        Assert.Equal([("Partly Dated", (int?)2024, 6)], await Albums());
    }

    [Fact]
    public async Task ScanLibrary_UndatedDiscFolder_JoinsTheDatedRelease_AndTakesItsDiscNumber()
    {
        // Overseer QA (Linux): "Two Disc Album" has its dated files in CD1/ and undated ones, without a disc tag, in CD2/
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var release = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Two Disc Album"));
        var cd1 = Directory.CreateDirectory(Path.Combine(release.FullName, "CD1"));
        var cd2 = Directory.CreateDirectory(Path.Combine(release.FullName, "CD2"));
        var source = Directory.GetFiles(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, "*.flac").Order().First();
        async Task Make(DirectoryInfo folder, string name, params string[] tags) => await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                "-t", "2", "-metadata", "album=Two Disc Album", "-metadata", "artist=QA Artist",
                .. tags.SelectMany(t => new[] { "-metadata", t }), "-c:a", "flac", "-y", Path.Combine(folder.FullName, name)])
            .ExecuteAsync();
        await Make(cd1, "01 dated.flac", "title=One", "track=1", "disc=1", "date=2024");
        await Make(cd1, "02 dated.flac", "title=Two", "track=2", "disc=1", "date=2024");
        await Make(cd2, "01 undated.flac", "title=Three", "track=1");
        await Make(cd2, "02 undated.flac", "title=Four", "track=2");
        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        await ScanLibrary(services, library);

        var albums = await services.TestDatabase.Context.Albums.AsNoTracking()
            .Where(a => a.Name == "Two Disc Album")
            .Select(a => new { a.ReleaseYear, Discs = a.Tracks.OrderBy(t => t.Title).Select(t => t.DiscNumber).ToList() })
            .ToListAsync();
        var album = Assert.Single(albums);
        Assert.Equal(2024, album.ReleaseYear);
        // Four, One, Three, Two
        Assert.Equal([2, 1, 2, 1], album.Discs);
    }

    [Fact]
    public async Task ScanLibrary_UntaggedFileReadAgain_JoinsTheReleaseItsStoredSiblingsMake()
    {
        // The upgrade path (Overseer QA on existing data): the untagged file was indexed as an album of its own, the
        // tagged files are stored already, and a rescan reads only the untagged file again
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var release = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "2021 - Mixed Formats"));
        var source = Directory.GetFiles(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, "*.flac").Order().First();
        async Task Make(string name, params string[] tags) => await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                .. tags.SelectMany(t => new[] { "-metadata", t }), "-c:a", "flac", "-y", Path.Combine(release.FullName, name)])
            .ExecuteAsync();
        var library = new MusicLibrary
        {
            LibraryPath = testFolder.FullName,
            LastScan = DateTime.UtcNow,
            AudioFiles = new List<AudioFile>()
        };
        services.TestDatabase.Context.MusicLibraries.Add(library);
        await services.TestDatabase.Context.SaveChangesAsync();

        await Make("06 - Mixed wav.flac");
        await ScanLibrary(services, library);
        for (var i = 1; i <= 3; i++)
            await Make($"0{i} - tagged.flac", "album=Mixed Formats", "album_artist=Mixed Artist",
                "artist=Mixed Artist", $"title=Tagged {i}", $"track={i}/6", "date=2024");
        await ScanLibrary(services, library);
        var storedRelease = await services.TestDatabase.Context.Albums.AsNoTracking()
            .Where(a => a.Name == "Mixed Formats").Select(a => new { a.Id, a.ReleaseYear }).SingleAsync();
        Assert.Equal(2024, storedRelease.ReleaseYear);

        async Task<List<(string File, string Album, int? Number, List<string> Artists)>> Tracks()
        {
            services.TestDatabase.Context.ChangeTracker.Clear();
            return (await services.TestDatabase.Context.Tracks.AsNoTracking()
                    .Where(t => t.AudioFile.Library.Id == library.Id)
                    .Select(t => new
                    {
                        File = t.AudioFile.FilePath, Album = t.Album.Name, t.TrackNumber,
                        Artists = t.Artists.Select(a => a.Artist.Name).ToList(),
                    })
                    .ToListAsync())
                .Select(t => (t.File, t.Album, t.TrackNumber, t.Artists))
                .ToList();
        }

        // Not read again: still apart, as before this change
        Assert.Equal(2, (await Tracks()).Select(t => t.Album).Distinct().Count());

        File.SetLastWriteTimeUtc(Path.Combine(release.FullName, "06 - Mixed wav.flac"), DateTime.UtcNow.AddMinutes(5));
        await ScanLibrary(services, library);

        var tracks = await Tracks();
        var adopted = tracks.Single(t => t.File.EndsWith("06 - Mixed wav.flac"));
        Assert.Equal("Mixed Formats", adopted.Album);
        Assert.Equal(["Mixed Artist"], adopted.Artists);
        Assert.Equal(6, adopted.Number);
        Assert.Single(tracks.Select(t => t.Album).Distinct());
        Assert.False(await services.TestDatabase.Context.Albums.AnyAsync(a => a.Name == "2021 - Mixed Formats"));
        // It joins the release itself (Overseer QA: a second "Mixed Formats" with year 0 had been made)
        var albums = await services.TestDatabase.Context.Albums.AsNoTracking().Where(a => a.Name.Contains("Mixed Formats")).Select(a => a.Id).ToListAsync();
        Assert.Equal([storedRelease.Id], albums);
    }

    [Fact]
    public void FolderImage_TakesWebp()
    {
        var folder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        File.WriteAllBytes(Path.Combine(folder.FullName, "folder.webp"), [0]);
        File.WriteAllBytes(Path.Combine(folder.FullName, "notes.txt"), [0]);

        Assert.Equal(Path.Combine(folder.FullName, "folder.webp"), AlbumArtworkSource.FolderImage(folder.FullName));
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
            atlTrack.AlbumArtist = "Modified Artist Name"; // else the album is still by the old artist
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

        // The tracks moved to the renamed album together; the old one, left empty, is gone
        Assert.Single(updatedTracks.Select(t => t.AlbumId).Distinct());
        Assert.False(await services.TestDatabase.Context.Albums.AnyAsync(a => a.Id == originalAlbumId));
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
    private static byte[] SolidPng(SkiaSharp.SKColor colour)
    {
        using var bitmap = new SkiaSharp.SKBitmap(40, 40);
        bitmap.Erase(colour);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>A pixel's colour, for asserting which picture an album got.</summary>
    private record Pixel(byte R, byte G, byte B);

    /// <summary>The colour in the middle of an image file.</summary>
    private static Pixel CentreColour(string path)
    {
        using var bitmap = SkiaSharp.SKBitmap.Decode(path);
        var c = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
        return new Pixel(c.Red, c.Green, c.Blue);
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
    private async Task<Pixel?> ArtworkColour(MusicLibrary library, string albumName)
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
        return CentreColour(original);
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
        await Tag(Copy(0, "a1.flac"), "Alpha EP", "A", SolidPng(SkiaSharp.SKColors.Red));
        await Tag(Copy(1, "a2.flac"), "Alpha EP", "A", null);
        await Tag(Copy(0, "b.flac"), "Beta Single", "B", SolidPng(SkiaSharp.SKColors.Blue));
        await Tag(Copy(1, "c.flac"), "Gamma", "C", null);
        await File.WriteAllBytesAsync(Path.Combine(downloads, "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));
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
        await Tag(red, "Alpha EP", "A", SolidPng(SkiaSharp.SKColors.Red));
        await Tag(plain, "Gamma", "C", null);
        var cover = Path.Combine(downloads, "cover.jpg");
        await File.WriteAllBytesAsync(cover, SolidPng(SkiaSharp.SKColors.Yellow));
        // And a proper album folder, whose folder image stays (the user's choice)
        var deltaFolder = Directory.CreateDirectory(Path.Combine(testFolder.FullName, "Delta")).FullName;
        var deltaTrack = Path.Combine(deltaFolder, "d.flac");
        File.Copy(source[0], deltaTrack);
        await Tag(deltaTrack, "Delta", "D", SolidPng(SkiaSharp.SKColors.Red));
        var deltaCover = Path.Combine(deltaFolder, "folder.jpg");
        await File.WriteAllBytesAsync(deltaCover, SolidPng(SkiaSharp.SKColors.Lime));
        var library = new MusicLibrary { LibraryPath = testFolder.FullName, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);

        // What the old indexer stored: both albums on the folder's cover.jpg, original size pointing at it
        var context = TestDatabase.Context;
        var artworkService = new ArtworkService(context, Substitute.For<ILogger<ArtworkService>>());
        var albumIds = await context.Tracks.Where(t => t.AudioFile.FilePath.StartsWith(downloads))
            .Select(t => t.AlbumId).Distinct().ToListAsync();
        await context.Artworks.Where(a => albumIds.Contains(a.AlbumId)).ExecuteDeleteAsync();
        context.Artworks.AddRange(await artworkService.ProcessArtworksParallel(albumIds.ToDictionary(id => id, _ => cover)));
        var deltaId = await context.Tracks.Where(t => t.AudioFile.FilePath == deltaTrack).Select(t => t.AlbumId).SingleAsync();
        await context.Artworks.Where(a => a.AlbumId == deltaId).ExecuteDeleteAsync();
        context.Artworks.AddRange(await artworkService.ProcessArtworksParallel(new() { [deltaId] = deltaCover }));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var repair = new ArtworkRepair(context, artworkService, Substitute.For<ILogger<ArtworkRepair>>());
        Assert.Equal(2, await repair.Run(CancellationToken.None));

        var alpha = await ArtworkColour(library, "Alpha EP");
        Assert.True(alpha is { R: > 200, G: < 50, B: < 50 }, $"Alpha EP: {alpha}");
        Assert.Null(await ArtworkColour(library, "Gamma"));
        Assert.Equal(0, await repair.Run(CancellationToken.None));   // nothing left to repair
        // Delta (2 of the 3 albums were repaired, not it) still shows its folder image, from a copy that outlives it
        File.Delete(deltaCover);
        var delta = await ArtworkColour(library, "Delta");
        Assert.True(delta is { G: > 200, R: < 50, B: < 50 }, $"Delta: {delta}");
    }

    private static async Task Tag(string file, string album, string artist, string albumArtist, string title,
        byte[]? picture = null, bool compilation = false)
    {
        var track = new ATL.Track(file)
        {
            Album = album, Artist = artist, AlbumArtist = albumArtist, Title = title, TrackTotal = 0, DiscTotal = 0,
        };
        track.EmbeddedPictures.Clear();
        if (picture != null)
            track.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(picture, ATL.PictureInfo.PIC_TYPE.Front));
        if (compilation)
            track.AdditionalFields["COMPILATION"] = "1";
        await track.SaveAsync();
    }

    private string CopyTestFile(string folder, int index, string name)
    {
        var source = Directory.GetFiles(TestDataRepository.NeptuneDiscovery.LibraryPath, "*.flac").Order().ToList();
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, name);
        File.Copy(source[index % source.Count], copy);
        return copy;
    }

    private record AlbumCredit(string Name, ArtistRole Role);

    /// <summary>The album's credits in order, by the name of its first track.</summary>
    private async Task<List<AlbumCredit>> AlbumCreditsOf(string trackPath)
    {
        var albumId = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == trackPath).Select(t => t.AlbumId).SingleAsync();
        return await TestDatabase.Context.Set<AlbumArtist>()
            .Where(l => l.AlbumsId == albumId)
            .OrderBy(l => l.AppearanceOrder)
            .Select(l => new AlbumCredit(l.ArtistWithRole.Artist.Name, l.ArtistWithRole.Role))
            .ToListAsync();
    }

    private async Task<Guid> AlbumIdOf(string trackPath) =>
        await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == trackPath).Select(t => t.AlbumId).SingleAsync();

    /// <summary>No album without tracks, no artist without a credit.</summary>
    private async Task AssertNoOrphans()
    {
        Assert.False(await TestDatabase.Context.Albums.AnyAsync(a => !a.Tracks.Any()));
        Assert.False(await TestDatabase.Context.ArtistsWithRoles.AnyAsync(r => !r.Tracks.Any() && !r.Albums.Any()));
        Assert.False(await TestDatabase.Context.Artists.AnyAsync(a => !TestDatabase.Context.ArtistsWithRoles.Any(r => r.ArtistId == a.Id)));
    }

    [Fact]
    public async Task ScanLibrary_SameAlbumName_DifferentAlbumArtists_AreTwoAlbums()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var downloads = Path.Combine(testFolder, "Downloads");
        var x = CopyTestFile(downloads, 0, "x.flac");
        var y = CopyTestFile(downloads, 1, "y.flac");
        await Tag(x, "Greatest Hits", "X", "X", "Song X");
        await Tag(y, "Greatest Hits", "Y", "Y", "Song Y");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);

        Assert.NotEqual(await AlbumIdOf(x), await AlbumIdOf(y));
        Assert.Equal([new AlbumCredit("X", ArtistRole.Main)], await AlbumCreditsOf(x));
        Assert.Equal([new AlbumCredit("Y", ArtistRole.Main)], await AlbumCreditsOf(y));
    }

    [Fact]
    public async Task ScanLibrary_OneFolder_AlbumTagsWithoutAlbumArtists_IsOneAlbumPerAlbumName()
    {
        // Downloads: album tags but no album artist tags. The album name stays part of the key.
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var downloads = Path.Combine(testFolder, "Downloads");
        var alpha1 = CopyTestFile(downloads, 0, "alpha1.flac");
        var alpha2 = CopyTestFile(downloads, 1, "alpha2.flac");
        var beta = CopyTestFile(downloads, 0, "beta.flac");
        var gamma = CopyTestFile(downloads, 1, "gamma.flac");
        await Tag(alpha1, "Alpha EP", "A", "", "Alpha One");
        await Tag(alpha2, "Alpha EP", "A", "", "Alpha Two");
        await Tag(beta, "Beta Single", "B", "", "Beta");
        await Tag(gamma, "Gamma", "C", "", "Gamma");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);

        var albums = new[] { await AlbumIdOf(alpha1), await AlbumIdOf(alpha2), await AlbumIdOf(beta), await AlbumIdOf(gamma) };
        Assert.Equal(albums[0], albums[1]);
        Assert.Equal(3, albums.Distinct().Count());
        Assert.Equal([new AlbumCredit("A", ArtistRole.Main)], await AlbumCreditsOf(alpha1));
    }

    [Fact]
    public async Task ScanLibrary_FolderOfUntaggedFiles_ByManyArtists_IsOneVariousArtistsCompilation_WithTheFolderImage()
    {
        // Like BOOTLEGGERS-DELIGHT-VOL-5: no album or album artist tag, a remix by a different artist in each file
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "BOOTLEGGERS-DELIGHT-VOL-5");
        var files = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            var file = CopyTestFile(folder, i, $"{i}.flac");
            await Tag(file, "", $"Artist {i}", "", $"Bootleg {i}", SolidPng(SkiaSharp.SKColors.Red));
            files.Add(file);
        }
        await File.WriteAllBytesAsync(Path.Combine(folder, "BOOTLEGGERS DELIGHT VOL 5.jpg"), SolidPng(SkiaSharp.SKColors.Lime));
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);

        var albumId = await AlbumIdOf(files[0]);
        foreach (var file in files)
            Assert.Equal(albumId, await AlbumIdOf(file));
        var credits = await AlbumCreditsOf(files[0]);
        Assert.Equal(new AlbumCredit("Various Artists", ArtistRole.Main), credits[0]);
        Assert.Equal(5, credits.Count(c => c.Role == ArtistRole.Guest));
        var album = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId);
        Assert.Equal(AlbumType.Compilation, album.Type);
        var cover = await ArtworkColour(library, "BOOTLEGGERS-DELIGHT-VOL-5");
        Assert.True(cover is { G: > 200, R: < 50, B: < 50 }, $"cover: {cover}");

        // As 5a59f62 left it: one album per artist, keyed "artist:". The upgrade and a rescan put it back together.
        var context = TestDatabase.Context;
        var splitIds = new List<Guid>();
        for (var i = 1; i < files.Count; i++)
        {
            var split = new Album
            {
                Name = "BOOTLEGGERS-DELIGHT-VOL-5", GroupKey = $"artist:artist {i}", Artists = [], SearchText = "",
                CreatedAt = DateTime.UtcNow,
            };
            context.Albums.Add(split);
            await context.SaveChangesAsync();
            await context.Tracks.Where(t => t.AudioFile.FilePath == files[i])
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.AlbumId, split.Id));
            splitIds.Add(split.Id);
        }
        await context.Albums.Where(a => a.Id == albumId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.GroupKey, "artist:artist 0"));
        // Each piece showed its file's embedded art (red), as 5a59f62 left them
        var artworkService = new ArtworkService(context, Substitute.For<ILogger<ArtworkService>>());
        await context.Artworks.Where(a => a.AlbumId == albumId).ExecuteDeleteAsync();
        var embedded = await artworkService.ExtractEmbeddedArtwork(new ATL.Track(files[0]));
        context.Artworks.AddRange(await artworkService.ProcessArtworksParallel(new() { [albumId] = embedded! }));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        Assert.True(await AlbumGroupingUpgrade.Run(context) >= files.Count);
        await ScanLibrary(services, library);
        context.ChangeTracker.Clear();

        var regrouped = await AlbumIdOf(files[0]);
        foreach (var file in files)
            Assert.Equal(regrouped, await AlbumIdOf(file));
        Assert.Equal(new AlbumCredit("Various Artists", ArtistRole.Main), (await AlbumCreditsOf(files[0]))[0]);
        await AssertNoOrphans();
        // And the folder image again, not the embedded art a split piece had
        cover = await ArtworkColour(library, "BOOTLEGGERS-DELIGHT-VOL-5");
        Assert.True(cover is { G: > 200, R: < 50, B: < 50 }, $"cover after regrouping: {cover}");
    }

    [Fact]
    public async Task ScanLibrary_AlbumArtistTag_MakesTheAlbumArtist_AndAFeaturedGuestIsNotOne()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Solo");
        var first = CopyTestFile(folder, 0, "1.flac");
        var second = CopyTestFile(folder, 1, "2.flac");
        await Tag(first, "Solo", "S", "S", "Intro");
        await Tag(second, "Solo", "S", "S", "Song (feat. G)");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);

        Assert.Equal([new AlbumCredit("S", ArtistRole.Main), new AlbumCredit("G", ArtistRole.Guest)], await AlbumCreditsOf(first));
    }

    [Fact]
    public async Task ScanLibrary_Compilation_IsOneAlbumByVariousArtists_AndAppearsOnForEachTrackArtist()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Now 1");
        var a = CopyTestFile(folder, 0, "1.flac");
        var b = CopyTestFile(folder, 1, "2.flac");
        var flagged = Path.Combine(testFolder, "Flagged");
        var c = CopyTestFile(flagged, 0, "1.flac");
        var d = CopyTestFile(flagged, 1, "2.flac");
        await Tag(a, "Now 1", "A", "Various Artists", "Song A");
        await Tag(b, "Now 1", "B", "Various Artists", "Song B");
        // No album artist, just the compilation flag
        await Tag(c, "Flagged Hits", "C", "", "Song C", compilation: true);
        await Tag(d, "Flagged Hits", "D", "", "Song D", compilation: true);
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);

        Assert.Equal(await AlbumIdOf(a), await AlbumIdOf(b));
        Assert.Equal([
            new AlbumCredit("Various Artists", ArtistRole.Main),
            new AlbumCredit("A", ArtistRole.Guest),
            new AlbumCredit("B", ArtistRole.Guest),
        ], await AlbumCreditsOf(a));
        Assert.Equal(await AlbumIdOf(c), await AlbumIdOf(d));
        Assert.Equal(new AlbumCredit("Various Artists", ArtistRole.Main), (await AlbumCreditsOf(c))[0]);

        var album = await TestDatabase.Context.Albums.SingleAsync(x => x.Id == TestDatabase.Context.Tracks
            .Where(t => t.AudioFile.FilePath == a).Select(t => t.AlbumId).Single());
        Assert.True(album.IsCompilation);
        Assert.Equal(AlbumType.Compilation, album.Type);

        // A's page: the compilation under "Appears on", not among A's releases
        var libraryService = new LibraryService(TestDatabase.Context, Substitute.For<IScanChannel>(),
            Substitute.For<ILogger<LibraryService>>(), Substitute.For<IEmbeddingService>(),
            Substitute.For<IArtworkMappingHelper>(), Substitute.For<IFavoritedMappingHelper>());
        var artistA = await TestDatabase.Context.Artists.SingleAsync(x => x.Name == "A");
        var page = (await libraryService.GetArtist(artistA.Id))!;
        Assert.Empty(page.Releases);
        Assert.Empty(page.FeaturedIn);
        Assert.Equal(["Now 1"], page.InCompilation.Select(x => x.Name));
    }

    [Fact]
    public async Task ScanLibrary_AlbumFolder_FolderImageWinsOverEmbeddedArt()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Epsilon");
        await Tag(CopyTestFile(folder, 0, "1.flac"), "Epsilon", "E", "E", "One", SolidPng(SkiaSharp.SKColors.Red));
        await Tag(CopyTestFile(folder, 1, "2.flac"), "Epsilon", "E", "E", "Two", SolidPng(SkiaSharp.SKColors.Red));
        await File.WriteAllBytesAsync(Path.Combine(folder, "folder.jpg"), SolidPng(SkiaSharp.SKColors.Lime));
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);

        var epsilon = await ArtworkColour(library, "Epsilon");
        Assert.True(epsilon is { G: > 200, R: < 50, B: < 50 }, $"Epsilon: {epsilon}");
    }

    private async Task<Pixel?> ArtworkColourOf(Guid albumId)
    {
        var artwork = await TestDatabase.Context.Artworks.AsNoTracking().FirstOrDefaultAsync(a => a.AlbumId == albumId);
        if (artwork == null)
            return null;
        return CentreColour(artwork.GetPath(ArtworkSize.Original)!);
    }

    [Fact]
    public async Task ScanLibrary_JunkEmbeddedPicture_TracksStillIndex_WithoutArtwork()
    {
        // Overseer QA: one FLAC with a corrupt embedded picture failed the whole scan (0 tracks)
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Junk Picture");
        var one = CopyTestFile(folder, 0, "1.flac");
        var two = CopyTestFile(folder, 1, "2.flac");
        var junk = new byte[3000];
        new Random(7).NextBytes(junk);
        junk[0] = 0xFF; junk[1] = 0xD8;   // a JPEG start, so the tag keeps it as image/jpeg
        await Tag(one, "Junk Picture", "J", "J", "One", junk);
        await Tag(two, "Junk Picture", "J", "J", "Two");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(2, await TestDatabase.Context.Tracks.CountAsync(t => t.AudioFile.FilePath.StartsWith(testFolder)));
        Assert.Null(await ArtworkColourOf(await AlbumIdOf(one)));
        // A half-built SK object's finalizer killed the process on Linux without fontconfig (Overseer QA)
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    [Fact]
    public async Task ScanLibrary_UnreadableFolderImage_NoArtwork_AndItsCopyIsRemoved()
    {
        // Overseer QA: a corrupt cover.jpg left its copy in Extracted Artwork, which nothing points at
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Corrupt");
        var one = CopyTestFile(folder, 0, "1.flac");
        await Tag(one, "Corrupt", "A", "A", "One");
        var marker = $"not an image {Guid.NewGuid()}";
        await File.WriteAllTextAsync(Path.Combine(folder, "cover.jpg"), marker);
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Null(await ArtworkColourOf(await AlbumIdOf(one)));
        var extracted = Coral.Configuration.ApplicationConfiguration.ExtractedArtwork;
        var copies = Directory.Exists(extracted)
            ? Directory.GetFiles(extracted).Where(f => new FileInfo(f).Length == marker.Length && File.ReadAllText(f) == marker)
            : [];
        Assert.Empty(copies);
    }

    [Fact]
    public async Task ScanLibrary_OneReleaseSplitByAlbumArtist_EveryPieceGetsTheFolderImage()
    {
        // Overseer QA on saturn: "Integral / KoolFM Guest Mix" split 18 + 3 by album artist, and the 3-track piece,
        // without embedded art, lost the folder's cover
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Integral");
        var one = CopyTestFile(folder, 0, "1.flac");
        var two = CopyTestFile(folder, 1, "2.flac");
        var three = CopyTestFile(folder, 0, "3.flac");
        await Tag(one, "Integral / Guest Mix", "A", "A", "One");
        await Tag(two, "Integral / Guest Mix", "A", "A", "Two");
        await Tag(three, "Integral / Guest Mix", "B", "B", "Three");
        await File.WriteAllBytesAsync(Path.Combine(folder, "folder.jpg"), SolidPng(SkiaSharp.SKColors.Lime));
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var a = await AlbumIdOf(one);
        var b = await AlbumIdOf(three);
        Assert.NotEqual(a, b);
        foreach (var album in new[] { a, b })
        {
            var colour = await ArtworkColourOf(album);
            Assert.True(colour is { G: > 200, R: < 50, B: < 50 }, $"{album}: {colour}");
        }

        // What the first regrouping left: the split-off piece without artwork. The repair gives it the folder's image.
        var context = TestDatabase.Context;
        await context.Artworks.Where(w => w.AlbumId == b).ExecuteDeleteAsync();
        context.ChangeTracker.Clear();
        var repair = new ArtworkRepair(context, new ArtworkService(context, Substitute.For<ILogger<ArtworkService>>()),
            Substitute.For<ILogger<ArtworkRepair>>());
        Assert.True(await repair.Run(CancellationToken.None) >= 1);
        context.ChangeTracker.Clear();
        var repaired = await ArtworkColourOf(b);
        Assert.True(repaired is { G: > 200, R: < 50, B: < 50 }, $"repaired: {repaired}");
        Assert.NotNull(await ArtworkColourOf(a));   // the piece that kept its cover still has it
    }

    [Fact]
    public async Task ArtworkRepair_AlbumWithoutArtwork_GetsItsEmbeddedPicture_WithoutTheFileChanging()
    {
        // Overseer Linux QA: art a scan couldn't read (no fontconfig) wasn't filled in after the library came back,
        // because the unchanged track isn't read again
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Embedded Only");
        var one = CopyTestFile(folder, 0, "1.flac");
        await Tag(one, "Embedded Only", "C", "C", "One", SolidPng(SkiaSharp.SKColors.Lime));
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);

        // What a scan without the image library left: the album, no artwork
        var context = TestDatabase.Context;
        context.ChangeTracker.Clear();
        var album = await AlbumIdOf(one);
        await context.Artworks.Where(w => w.AlbumId == album).ExecuteDeleteAsync();
        context.ChangeTracker.Clear();

        var repair = new ArtworkRepair(context, new ArtworkService(context, Substitute.For<ILogger<ArtworkService>>()),
            Substitute.For<ILogger<ArtworkRepair>>());
        Assert.True(await repair.Run(CancellationToken.None) >= 1);
        context.ChangeTracker.Clear();

        var colour = await ArtworkColourOf(album);
        Assert.True(colour is { G: > 200, R: < 50, B: < 50 }, $"repaired: {colour}");
    }

    [Fact]
    public async Task ScanLibrary_ReleaseFolder_WithAnUntaggedBonusFile_KeepsTheFolderImage_AMixesFolderDoesNot()
    {
        // Saturn: "Adam F - Colors" (tagged tracks plus an untagged bonus file) lost its cover.jpg in the regrouping
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var release = Path.Combine(testFolder, "Adam F - Colors (1997)");
        var one = CopyTestFile(release, 0, "1.flac");
        await Tag(one, "Colours", "Adam F", "Adam F", "Intro");
        await Tag(CopyTestFile(release, 1, "2.flac"), "Colours", "Adam F", "Adam F", "Circles");
        var bonus = CopyTestFile(release, 0, "bonus.flac");
        await Tag(bonus, "", "Adam F", "", "Circles (175bpm)");
        await File.WriteAllBytesAsync(Path.Combine(release, "cover.jpg"), SolidPng(SkiaSharp.SKColors.Lime));

        var mixes = Path.Combine(testFolder, "Mixes");
        var tagged = CopyTestFile(mixes, 0, "tagged.flac");
        await Tag(tagged, "Sundays 2015", "S", "S", "Roundup");
        await Tag(CopyTestFile(mixes, 1, "a.flac"), "", "X", "", "A");
        await Tag(CopyTestFile(mixes, 0, "b.flac"), "", "Y", "", "B");
        await File.WriteAllBytesAsync(Path.Combine(mixes, "stray.png"), SolidPng(SkiaSharp.SKColors.Yellow));
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        // The untagged bonus file joins the release (user decision, 2026-12-05), which keeps the folder's image
        Assert.Equal(await AlbumIdOf(one), await AlbumIdOf(bonus));
        var colour = await ArtworkColourOf(await AlbumIdOf(one));
        Assert.True(colour is { G: > 200, R: < 50, B: < 50 }, $"the release: {colour}");
        var mix = await ArtworkColourOf(await AlbumIdOf(tagged));
        Assert.False(mix is { R: > 200, G: > 200, B: < 50 }, $"the Mixes folder's stray image: {mix}");
    }

    [Theory]
    [InlineData(new[] { "A", "A", "A" }, true)]
    [InlineData(new[] { "A", "A", "" }, true)]       // an untagged bonus file
    [InlineData(new[] { "A", "", "" }, false)]       // one tagged mix among loose files
    [InlineData(new[] { "A", "B" }, false)]          // Downloads
    [InlineData(new[] { "", "" }, false)]
    public void OneRelease_CountsTaggedTracks(string[] tags, bool expected) =>
        Assert.Equal(expected, IndexerService.OneRelease(tags));

    [Fact]
    public async Task ScanLibrary_FileRenamedOnlyInCase_KeepsItsTrack_UnderTheNewSpelling()
    {
        // Saturn: "(Raw Q remix).flac" renamed to "(Raw Q Remix).flac" became a second track, the old one kept
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Life in Remixes");
        var before = CopyTestFile(folder, 0, "01 - Glimmer (Raw Q remix).flac");
        await Tag(before, "Life in Remixes", "T", "T", "Glimmer");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);
        var trackId = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == before).Select(t => t.Id).SingleAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        var after = Path.Combine(folder, "01 - Glimmer (Raw Q Remix).flac");
        File.Move(before, after);   // case-only: a real rename on a case-insensitive disk too
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var tracks = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath.StartsWith(folder))
            .Select(t => new { t.Id, t.AudioFile.FilePath }).ToListAsync();
        var track = Assert.Single(tracks);
        Assert.Equal(trackId, track.Id);
        Assert.Equal(after, track.FilePath);
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_StaleRowOfACaseOnlyRename_IsRemoved_WhereTheNewSpellingHasItsOwnTrack()
    {
        // What saturn already holds: both spellings indexed, the old one no longer on disk as spelled
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Re-Up");
        var kept = CopyTestFile(folder, 0, "01 - Song (Remix).flac");
        var other = CopyTestFile(folder, 1, "02 - Other.flac");
        await Tag(kept, "Re-Up", "V", "V", "Song");
        await Tag(other, "Re-Up", "V", "V", "Other");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);
        var keptId = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == kept).Select(t => t.Id).SingleAsync();
        // The old spelling's row: point the second file's row at it
        var stale = Path.Combine(folder, "01 - Song (remix).flac");
        await TestDatabase.Context.AudioFiles.Where(f => f.FilePath == other)
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.FilePath, stale));
        TestDatabase.Context.ChangeTracker.Clear();

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var paths = await TestDatabase.Context.AudioFiles.Where(f => f.FilePath.StartsWith(folder))
            .Select(f => f.FilePath).OrderBy(p => p).ToListAsync();
        Assert.Equal([kept, other], paths);   // the stale spelling is gone; 02 is indexed again under its own name
        Assert.Equal(keptId, await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == kept).Select(t => t.Id).SingleAsync());
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_PathIndexedTwice_KeepsTheNewestCopyOnly()
    {
        // Saturn: 10 files of "Eminem Presents The Re-Up" each had two AudioFile rows and two tracks
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var file = CopyTestFile(Path.Combine(testFolder, "Re-Up"), 0, "01 - Shady Narcotics.flac");
        await Tag(file, "Re-Up", "Eminem", "Various Artists", "Shady Narcotics");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);
        var context = TestDatabase.Context;
        var kept = await context.Tracks.Include(t => t.AudioFile).SingleAsync(t => t.AudioFile.FilePath == file);

        // The stale second copy: same path, never read again
        var copyFile = new AudioFile
        {
            // An older read of the file. Not DateTime.MinValue: EF takes that for "unset" and SQLite's default
            // (CURRENT_TIMESTAMP, whole seconds) can then make the stale copy the newer one
            Id = Guid.NewGuid(), FilePath = file, LibraryId = kept.AudioFile.LibraryId,
            UpdatedAt = kept.AudioFile.UpdatedAt.AddDays(-1),
            FileSizeInBytes = kept.AudioFile.FileSizeInBytes, AudioMetadataId = kept.AudioFile.AudioMetadataId,
        };
        context.AudioFiles.Add(copyFile);
        context.Tracks.Add(new Track
        {
            Id = Guid.NewGuid(), Title = kept.Title, AlbumId = kept.AlbumId, AudioFileId = copyFile.Id,
            SearchText = kept.SearchText, Artists = [], Genres = [],
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await ScanLibrary(services, library);
        context.ChangeTracker.Clear();

        var track = Assert.Single(await context.Tracks.Where(t => t.AudioFile.FilePath == file).ToListAsync());
        Assert.Equal(kept.Id, track.Id);
        Assert.Single(await context.AudioFiles.Where(f => f.FilePath == file).ToListAsync());
        await AssertNoOrphans();
    }

    private static async Task SetLabel(string file, string label)
    {
        var track = new ATL.Track(file);
        track.AdditionalFields["LABEL"] = label;
        await track.SaveAsync();
    }

    [Fact]
    public async Task ScanLibrary_TracksWithALabel_MoveToNewAlbums_WithoutATrackingConflict()
    {
        // Saturn, ab00579: moving tracks whose albums share a record label threw "another instance of RecordLabel
        // is already being tracked", which stopped the regrouping scan
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var downloads = Path.Combine(testFolder, "Downloads");
        var files = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var file = CopyTestFile(downloads, i, $"{i}.flac");
            await Tag(file, $"Album {i % 2}", $"Artist {i % 2}", "", $"Song {i}");
            await SetLabel(file, "Shared Label");
            files.Add(file);
        }
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);
        var ours = TestDatabase.Context.Tracks.Where(t => files.Contains(t.AudioFile.FilePath));
        var before = await ours.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        for (var i = 0; i < files.Count; i++)
        {
            await Tag(files[i], $"Album {i % 2} (Remastered)", $"Artist {i % 2}", $"Artist {i % 2}", $"Song {i}");
            await SetLabel(files[i], "Shared Label");
        }
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(await AlbumIdOf(files[0]), await AlbumIdOf(files[2]));
        Assert.Equal(await AlbumIdOf(files[1]), await AlbumIdOf(files[3]));
        Assert.NotEqual(await AlbumIdOf(files[0]), await AlbumIdOf(files[1]));
        var names = await ours.Select(t => t.Album.Name).Distinct().OrderBy(n => n).ToListAsync();
        Assert.Equal(["Album 0 (Remastered)", "Album 1 (Remastered)"], names);
        Assert.Equal(before, await ours.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync());
        Assert.All(await ours.Select(t => t.SearchText).ToListAsync(),
            text => Assert.Contains("(remastered)", text));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_RenamedAlbum_KeepsItsFavourite_AndLeavesNoOrphans()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Path.Combine(testFolder, "Zeta");
        var one = CopyTestFile(folder, 0, "1.flac");
        var two = CopyTestFile(folder, 1, "2.flac");
        await Tag(one, "Zeta", "Z", "Z", "One");
        await Tag(two, "Zeta", "Z", "Z", "Two");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);
        var oldAlbum = await AlbumIdOf(one);
        var trackIds = await TestDatabase.Context.Tracks.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = oldAlbum, CreatedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        await Tag(one, "Zeta (Deluxe)", "Z", "Z", "One");
        await Tag(two, "Zeta (Deluxe)", "Z", "Z", "Two");
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var newAlbum = await AlbumIdOf(one);
        Assert.NotEqual(oldAlbum, newAlbum);
        Assert.Equal(newAlbum, await AlbumIdOf(two));
        Assert.Equal([newAlbum], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        // Tracks are updated in place: playlists, plays and favourite tracks still point at them
        Assert.Equal(trackIds, await TestDatabase.Context.Tracks.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync());
        await AssertNoOrphans();
    }

    [Fact]
    public async Task AlbumGroupingUpgrade_SplitsAnAlbumMergedByTheOldKey_OnTheNextScan()
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var x = CopyTestFile(Path.Combine(testFolder, "X"), 0, "x.flac");
        var y = CopyTestFile(Path.Combine(testFolder, "Y"), 1, "y.flac");
        await Tag(x, "Greatest Hits", "X", "X", "Song X");
        await Tag(y, "Greatest Hits", "Y", "Y", "Song Y");
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);

        // What the old indexer stored: one "Greatest Hits" for both, no group key, a favourite on it
        var context = TestDatabase.Context;
        var merged = await AlbumIdOf(x);
        var other = await AlbumIdOf(y);
        await context.Tracks.Where(t => t.AlbumId == other).ExecuteUpdateAsync(set => set.SetProperty(t => t.AlbumId, merged));
        await context.Albums.Where(a => a.Id == other).ExecuteDeleteAsync();
        await context.Albums.Where(a => a.Id == merged).ExecuteUpdateAsync(set => set.SetProperty(a => a.GroupKey, (string?)null));
        context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = merged, CreatedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var trackIds = await context.Tracks.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync();

        Assert.True(await AlbumGroupingUpgrade.Run(context) >= 1);
        Assert.Equal(0, await AlbumGroupingUpgrade.Run(context));
        await ScanLibrary(services, library);
        context.ChangeTracker.Clear();

        Assert.NotEqual(await AlbumIdOf(x), await AlbumIdOf(y));
        Assert.Equal([new AlbumCredit("X", ArtistRole.Main)], await AlbumCreditsOf(x));
        Assert.Equal([new AlbumCredit("Y", ArtistRole.Main)], await AlbumCreditsOf(y));
        // The favourite stays on the album that kept its id (its key matched), which still exists
        var favourite = await context.FavoriteAlbums.Select(f => f.AlbumId).SingleAsync();
        Assert.Contains(favourite, new[] { await AlbumIdOf(x), await AlbumIdOf(y) });
        Assert.Equal(merged, favourite);
        Assert.Equal(trackIds, await context.Tracks.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync());
        await AssertNoOrphans();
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
        await File.WriteAllBytesAsync(Path.Combine(albumFolder, "back.png"), SolidPng(SkiaSharp.SKColors.Blue));
        await File.WriteAllBytesAsync(cover, SolidPng(SkiaSharp.SKColors.Lime));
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
