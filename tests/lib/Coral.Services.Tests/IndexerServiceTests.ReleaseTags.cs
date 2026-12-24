using System.Security.Cryptography;
using Coral.Database.Models;
using Coral.Services.DataMigrations;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Labels, catalog numbers, UPCs and release dates: read by a scan, following the files, and read once for libraries that exist.</summary>
public partial class IndexerServiceTests
{
    private record ReleaseValues(string? Label, string? CatalogNumber, string? Upc, string? ReleaseDate);

    private async Task<ReleaseValues> ReleaseValuesOf(Guid albumId) =>
        await TestDatabase.Context.Albums.AsNoTracking().Where(a => a.Id == albumId)
            .Select(a => new ReleaseValues(a.Label != null ? a.Label.Name : null, a.CatalogNumber, a.Upc, a.ReleaseDate))
            .SingleAsync();

    /// <summary>Writes the album, artist and title, and these release tags (null: removes it).</summary>
    private static async Task TagReleaseInfo(string file, string title, string? label = null, string? catalog = null,
        string? upc = null, DateTime? date = null, int year = 2021, Action<ATL.Track>? more = null)
    {
        var track = new ATL.Track(file)
        {
            Album = "Orbits", Artist = "Neptune", AlbumArtist = "Neptune", Title = title, TrackTotal = 0, DiscTotal = 0,
        };
        foreach (var name in new[] { "LABEL", "ORGANIZATION", "UPC", "BARCODE", "CATALOGNUMBER" })
            track.AdditionalFields.Remove(name);
        track.Publisher = "";
        track.CatalogNumber = catalog ?? "";
        if (label != null) track.AdditionalFields["LABEL"] = label;
        if (upc != null) track.AdditionalFields["UPC"] = upc;
        if (date != null) track.Date = date;
        else track.Year = year;
        more?.Invoke(track);
        await track.SaveAsync();
    }

    /// <summary>
    /// Writes one tag with ffmpeg, which keeps the others as they are. ATL writes a track number with the digits the
    /// file had ("01" makes 2145709200 "21"), and a date as a full timestamp.
    /// </summary>
    private static async Task FfmpegTag(string file, string key, string value)
    {
        var temp = file + ".tmp" + Path.GetExtension(file);
        await CliWrap.Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", file, "-map", "0:a", "-map_metadata", "0",
                "-metadata", $"{key}={value}", "-c", "copy", "-y", temp])
            .ExecuteAsync();
        File.Move(temp, file, overwrite: true);
    }

    private async Task<(IndexerServices Services, MusicLibrary Library, List<string> Files)> ReleaseAlbum(int count = 3)
    {
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var files = Enumerable.Range(0, count)
            .Select(i => CopyTestFile(Path.Combine(testFolder, "Orbits"), i, $"{i + 1:D2}.flac"))
            .ToList();
        return (services, new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() }, files);
    }

    [Fact]
    public async Task ScanLibrary_ReleaseTags_FollowTheFiles_AndTheAlbumKeepsItsIdDateAndFavourite()
    {
        var (services, library, files) = await ReleaseAlbum();
        for (var i = 0; i < files.Count; i++)
            await TagReleaseInfo(files[i], $"Moon {i}", "Moon Records", "MOON-001", "0123456789012", new DateTime(2021, 5, 14));
        await ScanLibrary(services, library);
        var albumId = await AlbumIdOf(files[0]);
        Assert.Equal(new ReleaseValues("Moon Records", "MOON-001", "0123456789012", "2021-05-14"), await ReleaseValuesOf(albumId));
        var created = (await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId)).CreatedAt;
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = albumId, UserId = TestDatabase.SignIn(), CreatedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        // Changed in every file
        for (var i = 0; i < files.Count; i++)
            await TagReleaseInfo(files[i], $"Moon {i}", "Orbit Records", "ORB-7", "4006381333931", new DateTime(2021, 6, 1));
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(new ReleaseValues("Orbit Records", "ORB-7", "4006381333931", "2021-06-01"), await ReleaseValuesOf(albumId));

        // Removed from every file: a year alone stays
        for (var i = 0; i < files.Count; i++)
            await TagReleaseInfo(files[i], $"Moon {i}");
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(new ReleaseValues(null, null, null, "2021"), await ReleaseValuesOf(albumId));
        Assert.All(files, f => Assert.Equal(albumId, AlbumIdOfSync(f)));
        var album = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId);
        Assert.Equal(created, album.CreatedAt);
        Assert.True(await TestDatabase.Context.FavoriteAlbums.AnyAsync(f => f.AlbumId == albumId));
        // A label nothing has is deleted
        Assert.False(await TestDatabase.Context.RecordLabels.AnyAsync());
        await AssertNoOrphans();
    }

    [Theory]
    [InlineData("CD1", "CD2")]
    [InlineData("CD2", "CD1")]
    public async Task ScanLibrary_FilesThatDiffer_TheMostCommonValueWins_WhateverTheOrder(string minorityFolder, string majorityFolder)
    {
        // One album in two folders: the folder a scan reads first doesn't decide
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var minority = CopyTestFile(Path.Combine(testFolder, "Orbits", minorityFolder), 0, "01.flac");
        var majority = new[]
        {
            CopyTestFile(Path.Combine(testFolder, "Orbits", majorityFolder), 1, "01.flac"),
            CopyTestFile(Path.Combine(testFolder, "Orbits", majorityFolder), 0, "02.flac"),
        };
        await TagReleaseInfo(minority, "Moon 0", "Zeta Records", "ZETA-1", "11111111", new DateTime(2021, 1, 2));
        await TagReleaseInfo(majority[0], "Moon 1", "Alpha Records", "ALPHA-1", "22222222", new DateTime(2021, 5, 14));
        await TagReleaseInfo(majority[1], "Moon 2", "Alpha Records", "ALPHA-1", "22222222", new DateTime(2021, 5, 14));
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var albumId = await AlbumIdOf(minority);
        Assert.All(majority, f => Assert.Equal(albumId, AlbumIdOfSync(f)));
        Assert.Equal(new ReleaseValues("Alpha Records", "ALPHA-1", "22222222", "2021-05-14"), await ReleaseValuesOf(albumId));
    }

    [Fact]
    public void AlbumDate_FullDatesFirst_ThenTheMostCommon_ThenTheEarliest()
    {
        Assert.Equal("2021-05-14", AlbumReleaseInfo.Date(["2021", "2021-05-14", "2021"], 2021));
        Assert.Equal("2021-03-01", AlbumReleaseInfo.Date(["2021-05-14", "2021-03-01"], 2021));
        Assert.Equal("2021-05-14", AlbumReleaseInfo.Date(["2021-03-01", "2021-05-14", "2021-05-14"], 2021));
        Assert.Equal("2021-05", AlbumReleaseInfo.Date(["2021-05", "2021"], 2021));
        // A date of another year doesn't count: the album's year alone
        Assert.Equal("2021", AlbumReleaseInfo.Date(["2019-05-14"], 2021));
        Assert.Equal("2021", AlbumReleaseInfo.Date([null], 2021));
        Assert.Null(AlbumReleaseInfo.Date([null], null));
        // ATL read no year (a date that can't exist): the date's year, when most tracks have a date of it
        Assert.Equal("2021", AlbumReleaseInfo.Date(["2021"], null));
        Assert.Equal("2021-05-14", AlbumReleaseInfo.Date(["2021-05-14", "2021", null], null));
        Assert.Null(AlbumReleaseInfo.Date(["2021-05-14", null], null));
        Assert.Null(AlbumReleaseInfo.Date(["2021-05-14", "2019", null], null));
    }

    [SkippableFact]
    public async Task ScanLibrary_AFolderAlbum_HasNoLabelCatalogNumberUpcOrDate_EvenWhenMostFilesHaveThem()
    {
        Ffmpeg.SkipUnlessInstalled();
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(testFolder, "Loose")).FullName;
        var source = Directory.GetFiles(TestDataRepository.NeptuneDiscovery.LibraryPath, "*.flac").Order().First();
        var files = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var path = Path.Combine(folder, $"{i + 1:D2}.flac");
            // No album tag. Three of the four files have a label, a catalogue number, a UPC and a date ATL reads no
            // year of, as of an ID3v2.3 TYER with a whole date in it
            string[] tags = i < 3
                ? ["-metadata", "date=2021-02-30", "-metadata", "LABEL=Alpha Records", "-metadata", "CATALOGNUMBER=ALPHA-1",
                    "-metadata", "UPC=11111111"]
                : [];
            await CliWrap.Cli.Wrap("ffmpeg")
                .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                    "-t", "1", "-metadata", "artist=Neptune", "-metadata", $"title=Moon {i}", ..tags,
                    "-c:a", "flac", "-y", path])
                .ExecuteAsync();
            files.Add(path);
        }
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };

        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var albumId = await AlbumIdOf(files[0]);
        Assert.All(files, f => Assert.Equal(albumId, AlbumIdOfSync(f)));
        var track = await TestDatabase.Context.Tracks.AsNoTracking().SingleAsync(t => t.AudioFile.FilePath == files[0]);
        Assert.Equal("ALPHA-1", track.OwnCatalogNumber);
        Assert.Equal(new ReleaseValues(null, null, null, null), await ReleaseValuesOf(albumId));
        var album = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId);
        Assert.DoesNotContain("alpha", album.SearchText);
    }

    [Fact]
    public async Task ScanLibrary_LabelFromOrganizationAndPublisher_AndUpc_AreFoundBySearch()
    {
        var (services, library, files) = await ReleaseAlbum(2);
        await TagReleaseInfo(files[0], "Moon 0", more: t =>
        {
            t.AdditionalFields["ORGANIZATION"] = "Crater Sounds";
            t.AdditionalFields["BARCODE"] = "5054284895840";
        });
        await TagReleaseInfo(files[1], "Moon 1", more: t => t.Publisher = "Crater Sounds");
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var albumId = await AlbumIdOf(files[0]);
        Assert.Equal(new ReleaseValues("Crater Sounds", null, "5054284895840", "2021"), await ReleaseValuesOf(albumId));
        var album = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId);
        Assert.Contains("crater sounds", album.SearchText);
        Assert.Contains("5054284895840", album.SearchText);
        var tracks = await TestDatabase.Context.Tracks.AsNoTracking().Where(t => t.AlbumId == albumId)
            .OrderBy(t => t.Title).Select(t => t.SearchText).ToListAsync();
        Assert.All(tracks, text => Assert.Contains("crater sounds", text));
        Assert.Contains("5054284895840", tracks[0]);
    }

    [SkippableFact]
    public async Task ScanLibrary_TrackNumberAboveFourDigits_IsNone()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (services, library, files) = await ReleaseAlbum(2);
        await TagReleaseInfo(files[0], "Moon 0");
        await TagReleaseInfo(files[1], "Moon 1");
        await FfmpegTag(files[0], "track", "2145709200");
        await FfmpegTag(files[1], "track", "9999");
        await ScanLibrary(services, library);

        var numbers = await TestDatabase.Context.Tracks.AsNoTracking().OrderBy(t => t.Title)
            .Where(t => files.Contains(t.AudioFile.FilePath)).Select(t => t.TrackNumber).ToListAsync();
        // No number: ATL gives 0, as for a file without one
        Assert.True(numbers[0] is null or 0);
        Assert.Equal(9999, numbers[1]);
    }

    [SkippableFact]
    public async Task ScanLibrary_ADateThatCantExist_GivesItsYear_AndKeepsTheAlbumWhenAFileChanges()
    {
        Ffmpeg.SkipUnlessInstalled();
        var services = CreateServices();
        var testFolder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(testFolder, "Orbits")).FullName;
        var source = Directory.GetFiles(TestDataRepository.NeptuneDiscovery.LibraryPath, "*.flac").Order().First();
        var files = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var path = Path.Combine(folder, $"{i + 1:D2}.flac");
            await CliWrap.Cli.Wrap("ffmpeg")
                .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                    "-t", "1", "-metadata", "album=Orbits", "-metadata", "artist=Neptune", "-metadata", $"title=Moon {i}",
                    "-metadata", "date=2021-02-30", "-c:a", "flac", "-y", path])
                .ExecuteAsync();
            files.Add(path);
        }
        var library = new MusicLibrary { LibraryPath = testFolder, AudioFiles = new List<AudioFile>() };
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();
        var albumId = await AlbumIdOf(files[0]);
        var album = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId);
        // Grouped by the year ATL reads (none), dated by the year the tag has
        Assert.True(album.ReleaseYear is null or 0);
        Assert.Equal("2021", album.ReleaseDate);
        Assert.Equal(albumId, await AlbumIdOf(files[1]));

        // One file changes: it stays on its album
        await FfmpegTag(files[1], "comment", "changed");
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(albumId, await AlbumIdOf(files[0]));
        Assert.Equal(albumId, await AlbumIdOf(files[1]));
        Assert.Equal("2021", (await ReleaseValuesOf(albumId)).ReleaseDate);
    }

    [SkippableFact]
    public async Task ReadReleaseTags_ReadsTheTagsOfALibraryScannedBefore_AndChangesNoAlbumOrFile()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (services, library, files) = await ReleaseAlbum();
        for (var i = 0; i < files.Count; i++)
            await TagReleaseInfo(files[i], $"Moon {i}", more: t =>
            {
                t.Publisher = "Moon Records";
                t.AdditionalFields["UPC"] = "0123456789012";
                t.CatalogNumber = "MOON-001";
                t.Date = new DateTime(2021, 5, 14);
            });
        await FfmpegTag(files[2], "track", "6357024");
        await ScanLibrary(services, library);
        var context = TestDatabase.Context;
        var albumId = await AlbumIdOf(files[0]);
        var me = TestDatabase.SignIn();
        context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = albumId, UserId = me, CreatedAt = DateTime.UtcNow });
        await context.SaveChangesAsync();

        // As the schema migration leaves a library scanned before this task: its values copied from the album, which
        // had no label (only LABEL was read), no UPC and a year alone. One file is missing.
        await context.Tracks.Where(t => t.AlbumId == albumId).ExecuteUpdateAsync(set => set
            .SetProperty(t => t.OwnLabelId, (Guid?)null).SetProperty(t => t.OwnUpc, (string?)null)
            .SetProperty(t => t.OwnCatalogNumber, "MOON-001").SetProperty(t => t.OwnReleaseDate, "2021")
            .SetProperty(t => t.TrackNumber, t => t.Title == "Moon 2" ? 6357024 : t.TrackNumber)
            .SetProperty(t => t.SearchText, t => t.Title)
            // Stored before Coral kept it. The album is named after its folder, as a folder album is
            .SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        await context.Albums.Where(a => a.Id == albumId).ExecuteUpdateAsync(set => set
            .SetProperty(a => a.LabelId, (Guid?)null).SetProperty(a => a.Upc, (string?)null)
            .SetProperty(a => a.ReleaseDate, "2021"));
        await context.RecordLabels.ExecuteDeleteAsync();
        context.ChangeTracker.Clear();
        var trackIds = await context.Tracks.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync();
        var albumIds = await context.Albums.OrderBy(a => a.Id).Select(a => new { a.Id, a.CreatedAt }).ToListAsync();
        var hidden = files[2] + ".away";
        File.Move(files[2], hidden);
        var hashes = files.Take(2).Select(f => new { Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), Written = File.GetLastWriteTimeUtc(f) }).ToList();

        var provider = new ServiceCollection().AddSingleton(context).AddLogging().BuildServiceProvider();
        await new ReadReleaseTags().Run(provider, CancellationToken.None);
        context.ChangeTracker.Clear();

        Assert.Equal(new ReleaseValues("Moon Records", "MOON-001", "0123456789012", "2021-05-14"), await ReleaseValuesOf(albumId));
        var album = await context.Albums.AsNoTracking().SingleAsync(a => a.Id == albumId);
        Assert.Contains("moon records", album.SearchText);
        Assert.Contains("0123456789012", album.SearchText);
        Assert.Equal(trackIds, await context.Tracks.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync());
        Assert.Equal(albumIds.Select(a => a.Id), await context.Albums.OrderBy(a => a.Id).Select(a => a.Id).ToListAsync());
        Assert.Equal(albumIds.Select(a => a.CreatedAt), await context.Albums.OrderBy(a => a.Id).Select(a => a.CreatedAt).ToListAsync());
        Assert.True(await context.FavoriteAlbums.AnyAsync(f => f.AlbumId == albumId));
        // The missing file keeps its album's values, and its number until its file is back
        var missing = await context.Tracks.AsNoTracking().SingleAsync(t => t.Title == "Moon 2");
        Assert.Equal("2021", missing.OwnReleaseDate);
        Assert.Equal(6357024, missing.TrackNumber);
        Assert.Equal(hashes, files.Take(2).Select(f => new { Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), Written = File.GetLastWriteTimeUtc(f) }).ToList());
        Assert.All(await context.Tracks.Where(t => t.AlbumId == albumId && t.Title != "Moon 2").Select(t => t.OwnAlbumTagged).ToListAsync(),
            tagged => Assert.True(tagged));
        // TrackSearch was filled once, and its update trigger is back
        Assert.Equal(await context.Tracks.CountAsync(),
            await context.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM TrackSearch").SingleAsync());
        var byLabel = await context.Database
            .SqlQueryRaw<string>("SELECT id AS Value FROM TrackSearch WHERE TrackSearch MATCH '\"moon records\"'").ToListAsync();
        Assert.Equal(2, byLabel.Count);
        await context.Tracks.Where(t => t.Title == "Moon 0")
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.SearchText, "saturn"));
        Assert.Single(await context.Database
            .SqlQueryRaw<string>("SELECT id AS Value FROM TrackSearch WHERE TrackSearch MATCH 'saturn'").ToListAsync());
        await TrackSearchText.Refresh(context, trackIds, CancellationToken.None);

        // Back, and run again: its number goes, and a second run changes nothing else
        File.Move(hidden, files[2]);
        await new ReadReleaseTags().Run(provider, CancellationToken.None);
        context.ChangeTracker.Clear();
        Assert.Null((await context.Tracks.AsNoTracking().SingleAsync(t => t.Title == "Moon 2")).TrackNumber);
        Assert.Equal(new ReleaseValues("Moon Records", "MOON-001", "0123456789012", "2021-05-14"), await ReleaseValuesOf(albumId));
        Assert.Equal(trackIds, await context.Tracks.OrderBy(t => t.Title).Select(t => t.Id).ToListAsync());
    }
}
