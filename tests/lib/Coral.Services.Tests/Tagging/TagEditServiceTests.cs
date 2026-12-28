using System.Collections.Immutable;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.Services.RemoteControl;
using Coral.Services.Tagging;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// The tag editor against a real scan: a made-up album copied from tests/Content, indexed, then edited. Saves into
/// the files and only into Coral, waiting writes and undo keep track ids and follow the rules of the plan.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public partial class TagEditServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture), IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"coral-tag-edit-{Guid.NewGuid():N}");
    private readonly Guid _user = Guid.NewGuid();
    private readonly PlayingTracks _playing = new();
    private readonly TagSaveProgress _progress = new();

    /// <summary>The user's save progress when the save asked for its scan: every file done.</summary>
    internal SaveProgressDto? ProgressAtRefresh { get; private set; }
    private readonly TagWriteQueue _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private MusicLibrary _library = null!;
    private TagUndoStore _undo = null!;

    public void Dispose()
    {
        _stop.Cancel();
        _transcoders.ForEach(t => t.Dispose());
        // On Windows a file a finished read left to the garbage collector (an image a scan decoded) is still open
        // for a moment: the folder goes once the finalizers have run
        for (var attempt = 0; Directory.Exists(_root); attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 10)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Re-reads the changed files as the server's scan would, at once.</summary>
    private sealed class ScanNow(TagEditServiceTests tests) : ILibraryRefresh
    {
        public async Task Refresh(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken, bool wait = true)
        {
            tests.ProgressAtRefresh = tests._progress.Of(tests._user);
            await ScanFiles(trackIds, cancellationToken);
        }

        private async Task ScanFiles(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken)
        {
            var context = tests.TestDatabase.Context;
            var files = await context.Tracks.Where(t => trackIds.Contains(t.Id)).Select(t => t.AudioFileId).ToListAsync(cancellationToken);
            await context.AudioFiles.Where(f => files.Contains(f.Id))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue), cancellationToken);
            try
            {
                await tests.Scan();
            }
            catch (UnauthorizedAccessException)
            {
                // A file nobody may read stops this scan; the server's scan worker logs it and goes on
                tests.TestDatabase.Context.ChangeTracker.Clear();
            }
        }
    }

    private IndexerService Indexer() => new(TestDatabase.Context,
        new SearchService(TestDatabase.Context, Substitute.For<IFavoritedMappingHelper>()),
        NullLogger<IndexerService>.Instance,
        new ArtworkService(TestDatabase.Context, NullLogger<ArtworkService>.Instance),
        Substitute.For<IEmbeddingService>());

    internal async Task Scan()
    {
        TestDatabase.Context.ChangeTracker.Clear();
        var indexer = Indexer();
        var scanner = new DirectoryScanner(TestDatabase.Context, NullLogger<DirectoryScanner>.Instance);
        await foreach (var _ in indexer.IndexDirectoryGroups(scanner.ScanLibrary(_library, false), _library, CancellationToken.None))
        {
        }
        await indexer.FinalizeIndexing(_library, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();
    }

    /// <param name="more">Puts more files into the album's folder before the scan.</param>
    private async Task<TagEditService> Start(Func<string, Task>? more = null)
    {
        var album = Path.Combine(_root, "Neptune - Discovery");
        Directory.CreateDirectory(album);
        foreach (var file in Directory.GetFiles(TestDataRepository.GetTestFolder("Neptune - Discovery - 2022 - FLAC")))
            File.Copy(file, Path.Combine(album, Path.GetFileName(file)));
        if (more != null)
            await more(album);
        _library = new MusicLibrary
        {
            Id = Guid.NewGuid(), LibraryPath = _root, AudioFiles = [], CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            LastScan = DateTime.MinValue,
        };
        TestDatabase.Context.MusicLibraries.Add(_library);
        TestDatabase.Context.Users.Add(new User { Id = _user, Username = $"admin-{_user:N}", PasswordHash = "", Role = UserRole.Admin });
        await TestDatabase.Context.SaveChangesAsync();
        await Scan();

        _undo = new TagUndoStore(Path.Combine(_root, ".undo"));
        _ = Task.Run(async () =>
        {
            await foreach (var work in _queue.Reader.ReadAllAsync(_stop.Token))
                await work(_stop.Token);
        });
        return Service();
    }

    /// <param name="steps">The steps it takes, for a test that stops it at one of them.</param>
    private TagEditService Service(TagSteps? steps = null)
    {
        return new TagEditService(TestDatabase.Context,
            new TagWriter(NullLogger<TagWriter>.Instance),
            _queue, _playing, new ScanNow(this), _undo, steps ?? new TagSteps(_undo, new OwnChanges(TimeProvider.System)),
            new ArtworkService(TestDatabase.Context, NullLogger<ArtworkService>.Instance),
            NullLogger<TagEditService>.Instance, _progress);
    }

    private async Task<Track> Track(string title) =>
        await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Include(t => t.Genre).FirstAsync(t => t.Title == title || t.Title.StartsWith(title));

    private async Task<Track> TrackById(Guid id) =>
        await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Include(t => t.Genre).FirstAsync(t => t.Id == id);

    private static TrackTagsChangeDto Change(Guid id, params (string Key, string? Value)[] tags) =>
        new(id, tags.ToDictionary(t => t.Key, t => t.Value));

    [SkippableFact]
    public async Task SaveInFiles_WritesTheFile_AndTheLibraryShowsIt_WithTheSameTrack()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");

        var result = await service.Save(_user, [Change(track.Id, ("title", "Gallileo (Tide Mix)"))], SaveTarget.Files, CancellationToken.None);

        Assert.Equal(FileOutcome.Saved, Assert.Single(result.Results).Outcome);
        Assert.Equal("Gallileo (Tide Mix)", TagWriter.Read(track.AudioFile.FilePath)!["title"]);
        var after = await TrackById(track.Id);
        Assert.Equal("Gallileo (Tide Mix)", after.Title);
    }

    [SkippableFact]
    public async Task ASave_SaysHowFarItIs_AndForgetsItWhenDone()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var tracks = await TestDatabase.Context.Tracks.AsNoTracking().Where(t => t.AudioFile.LibraryId == _library.Id).ToListAsync();

        await service.Save(_user, tracks.Select(t => Change(t.Id, ("genre", "Dub"))).ToList(), SaveTarget.Files, CancellationToken.None);

        Assert.Equal(new SaveProgressDto(SaveKind.Tags, tracks.Count, tracks.Count), ProgressAtRefresh);
        Assert.Null(service.Progress(_user));
    }

    [SkippableFact]
    public async Task AChangedAlbumName_SaysWhereTheAlbumWent_AndTheOldIdLeadsThere()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var tracks = await TestDatabase.Context.Tracks.AsNoTracking().Where(t => t.AudioFile.LibraryId == _library.Id).ToListAsync();
        var oldAlbum = Assert.Single(tracks.Select(t => t.AlbumId).Distinct());

        var result = await service.Save(_user, tracks.Select(t => Change(t.Id, ("album", "Discovery (Deluxe)"))).ToList(), SaveTarget.Files,
            CancellationToken.None);

        var move = Assert.Single(result.AlbumMoves);
        Assert.Equal(oldAlbum, move.From);
        var newAlbum = (await TrackById(tracks[0].Id)).AlbumId;
        Assert.NotEqual(oldAlbum, newAlbum);
        Assert.Equal(newAlbum, move.To);
        Assert.Equal(newAlbum, await AlbumRedirects.Resolve(TestDatabase.Context, oldAlbum));

        // Undo goes back: the album moves again, and gets its old id back
        var undone = (await service.Undo(_user, CancellationToken.None))!;
        var back = Assert.Single(undone.AlbumMoves);
        Assert.Equal(newAlbum, back.From);
        Assert.Equal(oldAlbum, back.To);

        // A change that keeps the album: no move
        var again = await service.Save(_user, [Change(tracks[0].Id, ("comment", "a note"))], SaveTarget.Files, CancellationToken.None);
        Assert.Empty(again.AlbumMoves);
    }

    [SkippableFact]
    public async Task SaveInCoral_LeavesTheFile_AndSurvivesARescanOfAChangedFile()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        var before = await File.ReadAllBytesAsync(track.AudioFile.FilePath);

        await service.Save(_user, [Change(track.Id, ("title", "Gallileo (Coral)"))], SaveTarget.Coral, CancellationToken.None);

        Assert.Equal(before, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
        Assert.Equal("Gallileo (Coral)", (await TrackById(track.Id)).Title);

        // Another tag of the file changes later: the Coral-only title stays, and the file's own is kept beside it
        await service.Save(_user, [Change(track.Id, ("comment", "a note"))], SaveTarget.Files, CancellationToken.None);
        await Scan();
        Assert.Equal("Gallileo (Coral)", (await TrackById(track.Id)).Title);
        var tags = (await service.GetTags(track.Id, CancellationToken.None))!;
        var title = tags.Tags.Single(t => t.Key == "title");
        Assert.True(title.CoralOnly);
        Assert.Equal("Gallileo", title.FileValue);
    }

    [SkippableFact]
    public async Task PlayingFile_Waits_ShowsAtOnce_AndIsWrittenWhenFree()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        var before = await File.ReadAllBytesAsync(track.AudioFile.FilePath);
        _playing.Update([track.Id]);

        var result = await service.Save(_user, [Change(track.Id, ("title", "First"))], SaveTarget.Files, CancellationToken.None);
        // A second save while it waits: per tag, the last value wins
        await service.Save(_user, [Change(track.Id, ("title", "Second"), ("mood", "calm"))], SaveTarget.Files, CancellationToken.None);

        Assert.Equal(FileOutcome.Waiting, Assert.Single(result.Results).Outcome);
        Assert.Equal(1, result.Saved);
        Assert.Equal(before, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
        Assert.Equal("Second", (await TrackById(track.Id)).Title);

        _playing.Update([]);
        await service.WriteWaiting(null, CancellationToken.None);

        var file = TagWriter.Read(track.AudioFile.FilePath)!;
        Assert.Equal("Second", file["title"]);
        Assert.Equal("calm", file["mood"]);
        Assert.False(await TestDatabase.Context.TagOverrides.AnyAsync(o => o.TrackId == track.Id));
    }

    [SkippableFact]
    public async Task UndoAfterAWaitingWrite_GivesBackTheOldBytes()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        var before = await File.ReadAllBytesAsync(track.AudioFile.FilePath);
        _playing.Update([track.Id]);
        await service.Save(_user, [Change(track.Id, ("title", "Later"))], SaveTarget.Files, CancellationToken.None);
        _playing.Update([]);
        await service.WriteWaiting(null, CancellationToken.None);
        Assert.Equal("Later", TagWriter.Read(track.AudioFile.FilePath)!["title"]);

        var undone = (await service.Undo(_user, CancellationToken.None))!;

        Assert.All(undone.Results, r => Assert.Equal(FileOutcome.Saved, r.Outcome));
        Assert.Equal(before, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
        Assert.StartsWith("Gallileo", (await TrackById(track.Id)).Title);
    }

    [SkippableFact]
    public async Task WaitingFile_ChangedByAnotherApp_KeepsItsChanges_AndItsValueOfTheSameTag()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        _playing.Update([track.Id]);
        await service.Save(_user, [Change(track.Id, ("title", "Coral's title"), ("genre", "Ambient"))], SaveTarget.Files, CancellationToken.None);

        // Another app changes the title and the album while Coral waits
        var other = new TagWriter(NullLogger<TagWriter>.Instance);
        await other.WriteAsync(track.AudioFile.FilePath, new TagChanges(new Dictionary<string, string?> { ["title"] = "App's title", ["album"] = "App's album" }), null, CancellationToken.None);

        _playing.Update([]);
        await service.WriteWaiting(null, CancellationToken.None);

        var file = TagWriter.Read(track.AudioFile.FilePath)!;
        Assert.Equal("App's title", file["title"]);
        Assert.Equal("App's album", file["album"]);
        Assert.Equal("Ambient", file["genre"]);
        Assert.Equal("App's title", (await TrackById(track.Id)).Title);
    }

    [SkippableFact]
    public async Task Undo_TakesBackTheLastSaveOnly()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        await service.Save(_user, [Change(track.Id, ("title", "One"))], SaveTarget.Files, CancellationToken.None);
        await service.Save(_user, [Change(track.Id, ("title", "Two"))], SaveTarget.Files, CancellationToken.None);

        await service.Undo(_user, CancellationToken.None);

        Assert.Equal("One", TagWriter.Read(track.AudioFile.FilePath)!["title"]);
        Assert.Null(await service.Undo(_user, CancellationToken.None));
    }

    [SkippableFact]
    public async Task AWmaFile_CanOnlyBeSavedInCoral()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async album => await TagFixtures.Wma(album));
        var wma = await File_("a.wma");

        var tags = (await service.GetTags(wma.Id, CancellationToken.None))!;
        Assert.False(tags.Writable);
        Assert.Equal(TagEditService.FormatReason, tags.NotWritable);
        // A number the file doesn't have is empty, never 0
        Assert.DoesNotContain(tags.Tags, t => t.Key is "track" or "tracktotal" or "disc" or "disctotal" && t.Value == "0");

        var result = await service.Save(_user, [Change(wma.Id, ("genre", "Dub"))], SaveTarget.Files, CancellationToken.None);
        var file = Assert.Single(result.Results);
        Assert.Equal(TagEditService.FormatReason, file.Reason);
        Assert.True(file.CanSaveInCoral);
    }

    /// <summary>An M4A: saved into the file, read by the scan (also the ISRC), undone byte for byte.</summary>
    [SkippableFact]
    public async Task M4aFiles_AreSavedAndUndone()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async album =>
        {
            await TagFixtures.Mp4(album, new());
            await TagFixtures.Mp4(album, new("first", Codec: "alac"), name: "b.alac");
        });
        var tracks = new[] { await File_("a.m4a"), await File_("b.alac") };
        var before = tracks.Select(t => File.ReadAllBytes(t.AudioFile.FilePath)).ToList();
        Assert.True((await service.GetTags(tracks[0].Id, CancellationToken.None))!.Writable);

        var result = await service.Save(_user, tracks.Select(t => Change(t.Id, ("title", "Sun Song"), ("genre", "Dub"), ("track", "01"), ("isrc", "GBAAA2100001"))).ToList(),
            SaveTarget.Files, CancellationToken.None);

        Assert.Equal(2, result.Saved);
        foreach (var track in tracks)
        {
            var scanned = await TrackById(track.Id);
            Assert.Equal(("Sun Song", "Dub", 1, "GBAAA2100001"), (scanned.Title, scanned.Genre!.Name, scanned.TrackNumber, scanned.Isrc));
        }

        await service.Undo(_user, CancellationToken.None);
        Assert.Equal(before, tracks.Select(t => File.ReadAllBytes(t.AudioFile.FilePath)));
        Assert.All(tracks, t => Assert.Equal("Moon Song", TrackById(t.Id).Result.Title));
    }

    [SkippableFact]
    public async Task AnM4aThatCantHoldAValue_SaysWhich_AndOffersCoral()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(album => TagFixtures.Mp4(album, new()));
        var track = await File_("a.m4a");
        var before = await File.ReadAllBytesAsync(track.AudioFile.FilePath);

        var file = Assert.Single((await service.Save(_user, [Change(track.Id, ("bpm", "174.5"))], SaveTarget.Files, CancellationToken.None)).Results);

        Assert.Equal(("M4A files can only hold a whole number as BPM.", true), (file.Reason, file.CanSaveInCoral));
        Assert.Equal(1, (await service.Save(_user, [Change(track.Id, ("bpm", "174.5"))], SaveTarget.Coral, CancellationToken.None)).Saved);
        Assert.Equal(174.5, (await TrackById(track.Id)).Bpm);
        Assert.Equal(before, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
    }

    [SkippableFact]
    public async Task AnIsrcRemovedInCoral_DoesNotComeBackFromAnM4a()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(album => TagFixtures.Mp4(album, new(), [TagFixtures.AtomText("©nam", "Tone"), TagFixtures.Freeform("com.apple.iTunes", "ISRC", "GBAAA2100001")]));
        var track = await File_("a.m4a");
        Assert.Equal("GBAAA2100001", track.Isrc);
        Assert.Contains("gbaaa2100001", track.SearchText, StringComparison.OrdinalIgnoreCase);

        await service.Save(_user, [Change(track.Id, ("isrc", null))], SaveTarget.Coral, CancellationToken.None);
        File.SetLastWriteTimeUtc(track.AudioFile.FilePath, DateTime.UtcNow.AddMinutes(1));
        await Scan();

        var scanned = await TrackById(track.Id);
        Assert.True(string.IsNullOrEmpty(scanned.Isrc));
        Assert.DoesNotContain("gbaaa2100001", scanned.SearchText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A WAV with INFO only: saved into the file, read by the scan, undone byte for byte.</summary>
    [SkippableFact]
    public async Task AWavAndAnAiff_AreSavedAndUndone()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async album =>
        {
            foreach (var aiff in new[] { false, true })
                await TagFixtures.Tagged(album, aiff, 16);
        });
        var tracks = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile)
            .Where(t => t.AudioFile.FilePath.Contains("a.wav") || t.AudioFile.FilePath.Contains("a.aiff")).ToListAsync();
        Assert.Equal(2, tracks.Count);
        var before = tracks.Select(t => File.ReadAllBytes(t.AudioFile.FilePath)).ToList();

        var result = await service.Save(_user, tracks.Select(t => Change(t.Id, ("title", "Sun Song"), ("genre", "Dub"))).ToList(), SaveTarget.Files, CancellationToken.None);

        Assert.Equal(2, result.Saved);
        foreach (var track in tracks)
        {
            Assert.Equal("Sun Song", TagWriter.Read(track.AudioFile.FilePath)!["title"]);
            var scanned = await TrackById(track.Id);
            Assert.Equal("Sun Song", scanned.Title);
            Assert.Equal("Dub", scanned.Genre!.Name);
        }

        await service.Undo(_user, CancellationToken.None);
        Assert.Equal(before, tracks.Select(t => File.ReadAllBytes(t.AudioFile.FilePath)));
        Assert.All(tracks, t => Assert.Equal("Moon Song", TrackById(t.Id).Result.Title));
    }

    /// <summary>A whole tag behind a chunk with a wrong size: never written, and the change can be saved in Coral.</summary>
    [SkippableFact]
    public async Task AWavWithAHiddenTag_CanOnlyBeSavedInCoral()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = "";
        var service = await Start(async album =>
        {
            path = Path.Combine(album, "Hidden.wav");
            await File.WriteAllBytesAsync(path, TagFixtures.ChunkFile(false,
                [.. await TagFixtures.Audio(album, false), new("JUNK", new byte[8]), new("\0\0\0\0", []), new("id3 ", TagFixtures.SmallId3(("TIT2", "Hidden")))]));
        });
        var before = await File.ReadAllBytesAsync(path);
        var track = await File_("Hidden.wav");

        Assert.Equal(TagEditService.FormReason, (await service.GetTags(track.Id, CancellationToken.None))!.NotWritable);
        var file = Assert.Single((await service.Save(_user, [Change(track.Id, ("genre", "Dub"))], SaveTarget.Files, CancellationToken.None)).Results);
        Assert.Equal(TagEditService.FormReason, file.Reason);
        Assert.True(file.CanSaveInCoral);
        Assert.Equal(1, (await service.Save(_user, [Change(track.Id, ("genre", "Dub"))], SaveTarget.Coral, CancellationToken.None)).Saved);

        Assert.Equal("Dub", (await TrackById(track.Id)).Genre!.Name);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [SkippableFact]
    public async Task AnEmptyAiff_OpensInTheEditor()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = "";
        var service = await Start(async album => path = await TagFixtures.Tagged(album, aiff: true, 16));
        var track = await File_("a.aiff");
        await File.WriteAllBytesAsync(path, []);

        var tags = (await service.GetTags(track.Id, CancellationToken.None))!;

        Assert.False(tags.Writable);
        Assert.Equal(TagEditService.FormReason, tags.NotWritable);
    }

    [SkippableFact]
    public async Task ReadOnlyFile_IsNotSaved_AndOffersCoral()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        File.SetAttributes(track.AudioFile.FilePath, FileAttributes.ReadOnly);
        try
        {
            var result = await service.Save(_user, [Change(track.Id, ("title", "x"))], SaveTarget.Files, CancellationToken.None);

            var file = Assert.Single(result.Results);
            Assert.Equal(FileOutcome.NotSaved, file.Outcome);
            Assert.Equal(TagEditService.ReadOnlyReason, file.Reason);
            Assert.True(file.CanSaveInCoral);
        }
        finally
        {
            File.SetAttributes(track.AudioFile.FilePath, FileAttributes.Normal);
        }
    }

    [SkippableFact]
    public async Task Undo_GivesBackTheFileByteForByte_RepeatedFieldsAndTwoNames()
    {
        Ffmpeg.SkipUnlessInstalled();
        string mp3 = "";
        var service = await Start(async folder => mp3 = await TagFixtures.Mp3(folder, 3, "03 - Extra.mp3", repeated: true));
        var before = await File.ReadAllBytesAsync(mp3);
        var track = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).FirstAsync(t => t.AudioFile.FilePath == mp3);

        // The editor shows both labels and how many there are
        var label = (await service.GetTags(track.Id, CancellationToken.None))!.Tags.Single(t => t.Key == "label");
        Assert.Equal(2, label.Count);
        Assert.Equal("Tide Records; Other Org", label.Value);

        // A save of another tag keeps both, byte for byte
        await service.Save(_user, [Change(track.Id, ("title", "Sun"))], SaveTarget.Files, CancellationToken.None);
        Assert.Equal("Tide Records; Other Org", TagWriter.Read(mp3)!["label"]);

        // An edit of the label, then Undo: the file is as it was before both saves... of the last one
        var afterTitle = await File.ReadAllBytesAsync(mp3);
        await service.Save(_user, [Change(track.Id, ("label", "Wave"), ("comment", "x"))], SaveTarget.Files, CancellationToken.None);
        await service.Undo(_user, CancellationToken.None);
        Assert.Equal(afterTitle, await File.ReadAllBytesAsync(mp3));

        Assert.NotEqual(before, afterTitle);
    }

    [SkippableFact]
    public async Task Undo_WithTheKeptTagGone_LeavesTheFileAsItIs()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        await service.Save(_user, [Change(track.Id, ("title", "Mine"))], SaveTarget.Files, CancellationToken.None);
        var saved = await File.ReadAllBytesAsync(track.AudioFile.FilePath);
        foreach (var kept in Directory.EnumerateFiles(Path.Combine(_root, ".undo"), "*.tag", SearchOption.AllDirectories))
            File.Delete(kept);

        var result = await service.Undo(_user, CancellationToken.None);

        Assert.Equal(saved, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
        Assert.Equal(TagEditService.ChangedSinceSave, Assert.Single(result!.Results).Reason);
    }

    // MARK: Coral deletes, hides or replaces a file only when it can prove it is its own write in a save that isn't finished

    /// <summary>Another program writes to a file after the save, then Undo: its bytes stay, and the file says so.</summary>
    [SkippableFact]
    public async Task Undo_AfterAnotherProgramWroteTheFile_LeavesItsBytes()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        await service.Save(_user, [Change(track.Id, ("title", "Mine"))], SaveTarget.Files, CancellationToken.None);
        // Another program: a rating and DJ markers
        var other = new TagWriter(NullLogger<TagWriter>.Instance);
        Assert.True((await other.WriteAsync(track.AudioFile.FilePath,
            new TagChanges(new Dictionary<string, string?> { ["rating"] = "5", ["serato_markers"] = "made up" }), null, CancellationToken.None)).Ok);
        var theirs = await File.ReadAllBytesAsync(track.AudioFile.FilePath);

        var undone = (await service.Undo(_user, CancellationToken.None))!;

        Assert.Equal(theirs, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
        var file = Assert.Single(undone.Results, r => r.TrackId == track.Id);
        Assert.Equal(FileOutcome.NotSaved, file.Outcome);
        Assert.Equal(TagEditService.ChangedSinceSave, file.Reason);
    }

    /// <summary>An Undo that can't put a file back keeps what it needs: a second Undo puts it back.</summary>
    [SkippableFact]
    public async Task AFailedUndo_CanBeTriedAgain()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        var before = await File.ReadAllBytesAsync(track.AudioFile.FilePath);
        await service.Save(_user, [Change(track.Id, ("title", "Mine"))], SaveTarget.Files, CancellationToken.None);

        TagsSaveResultDto first;
        // .NET holds FileShare.None with a lock other .NET opens honour, on every system
        await using (new FileStream(track.AudioFile.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            first = (await service.Undo(_user, CancellationToken.None))!;
        var held = Assert.Single(first.Results, r => r.TrackId == track.Id);
        Assert.Equal(FileOutcome.NotSaved, held.Outcome);
        Assert.Equal(TagEditService.InUseReason, held.Reason);

        var second = (await service.Undo(_user, CancellationToken.None))!;

        Assert.Equal(FileOutcome.Saved, Assert.Single(second.Results, r => r.TrackId == track.Id).Outcome);
        Assert.Equal(before, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
    }

    /// <summary>A file Coral may not read: that file says so, and the others are saved.</summary>
    [SkippableFact]
    public async Task AFileCoralMayNotRead_SaysSo_AndTheOthersAreSaved()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(System.OperatingSystem.IsWindows(), "The test takes the right to read with a Unix file mode");
        var service = await Start();
        var tracks = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => t.AudioFile.LibraryId == _library.Id).ToListAsync();
        var locked = tracks[0].AudioFile.FilePath;
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Skip.If(CanRead(locked), "Runs as a user who may read anything");
            var result = await service.Save(_user, tracks.Select(t => Change(t.Id, ("genre", "Dub"))).ToList(), SaveTarget.Files, CancellationToken.None);

            Assert.Equal(TagEditService.CannotReadReason, result.Results.Single(r => r.TrackId == tracks[0].Id).Reason);
            Assert.All(result.Results.Where(r => r.TrackId != tracks[0].Id), r => Assert.Equal(FileOutcome.Saved, r.Outcome));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static bool CanRead(string path)
    {
        try
        {
            using var _ = File.OpenRead(path);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// A record a power cut left as zeros: it is kept with what its folder keeps, the start leaves it, and saves and Undo
    /// of that user say so. It never counts as empty.
    /// </summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecordThatCantBeRead_IsKept_AndStopsSaves(bool zeros)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (service, ids) = await AlbumWithPlaylist();
        await service.Save(_user, [Change(ids[0], ("title", "Mine"))], SaveTarget.Files, CancellationToken.None);
        var record = Path.Combine(_root, ".undo", $"{_user}.json");
        var text = await File.ReadAllBytesAsync(record);
        await File.WriteAllBytesAsync(record, zeros ? new byte[text.Length] : text[..(text.Length / 2)]);
        var kept = Directory.EnumerateFiles(Path.Combine(_root, ".undo"), "*.tag", SearchOption.AllDirectories).ToList();
        Assert.NotEmpty(kept);

        await Service().Recover(CancellationToken.None);
        var save = await Assert.ThrowsAsync<TagEditException>(() =>
            Service().Save(_user, [Change(ids[0], ("genre", "Dub"))], SaveTarget.Files, CancellationToken.None));
        var undone = await Assert.ThrowsAsync<TagEditException>(() => Service().Undo(_user, CancellationToken.None));

        Assert.Equal(TagEditService.DamagedReason, save.Message);
        Assert.Equal(TagEditService.DamagedReason, undone.Message);
        Assert.All(kept, f => Assert.True(File.Exists(f)));
        Assert.True(File.Exists(record));
    }

    /// <summary>The server's scan after a save fails (a file nobody may read): the save is done, and says so.</summary>
    [SkippableFact]
    public async Task AScanThatFailsAfterASave_NeverFailsTheSave()
    {
        Ffmpeg.SkipUnlessInstalled();
        await Start();
        var track = await Track("Gallileo");
        var scans = Substitute.For<Coral.Services.ChannelWrappers.IScanChannel>();
        scans.Queue(Arg.Any<Coral.Services.ChannelWrappers.ScanJob>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                ci.Arg<Coral.Services.ChannelWrappers.ScanJob>().Done?.SetException(new UnauthorizedAccessException("Permission denied"));
                return ValueTask.CompletedTask;
            });
        var refresh = new LibraryRefresh(TestDatabase.Context, scans, NullLogger<LibraryRefresh>.Instance);

        await refresh.Refresh([track.Id], CancellationToken.None);
    }

    // MARK: A power cut at every step

    /// <summary>A track's file: where the library says it is, and its bytes.</summary>
    private sealed record TrackFile(string Path, byte[] Bytes);

    /// <summary>The library as a user sees it: each track's file, every other file in the music folder, playlists and plays.</summary>
    private sealed record LibraryState(Dictionary<Guid, TrackFile> Tracks, Dictionary<string, byte[]> Others, int PlaylistRows, int Plays)
    {
        public bool SameAs(LibraryState other) =>
            Tracks.Count == other.Tracks.Count && PlaylistRows == other.PlaylistRows && Plays == other.Plays
            && Tracks.All(t => other.Tracks.TryGetValue(t.Key, out var o) && o.Path == t.Value.Path && o.Bytes.AsSpan().SequenceEqual(t.Value.Bytes))
            && Others.Count == other.Others.Count
            && Others.All(f => other.Others.TryGetValue(f.Key, out var o) && o.AsSpan().SequenceEqual(f.Value));

        public string Describe() =>
            string.Join(", ", Tracks.Values.Select(t => $"{Path.GetFileName(t.Path)}:{t.Bytes.Length}").Concat(Others.Select(f => $"{Path.GetFileName(f.Key)}:{f.Value.Length}")));
    }

    private async Task<LibraryState> Capture()
    {
        TestDatabase.Context.ChangeTracker.Clear();
        var tracks = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => t.AudioFile.LibraryId == _library.Id).ToListAsync();
        var files = new Dictionary<Guid, TrackFile>();
        foreach (var t in tracks)
            files[t.Id] = new TrackFile(t.AudioFile.FilePath, File.Exists(t.AudioFile.FilePath) ? await File.ReadAllBytesAsync(t.AudioFile.FilePath) : []);
        var store = Path.Combine(_root, ".undo") + Path.DirectorySeparatorChar;
        var others = new Dictionary<string, byte[]>();
        foreach (var file in Directory.EnumerateFiles(_root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            if (!file.StartsWith(store) && !tracks.Any(t => t.AudioFile.FilePath == file))
                others[file] = await File.ReadAllBytesAsync(file);
        }
        var ids = files.Keys.ToList();
        return new LibraryState(files, others, await TestDatabase.Context.PlaylistTracks.CountAsync(p => ids.Contains(p.TrackId)),
            await TestDatabase.Context.TrackPlays.CountAsync(p => ids.Contains(p.TrackId)));
    }

    /// <summary>Runs an operation with a stop at step <paramref name="at"/>; false when it ran to its end first.</summary>
    private async Task<bool> StoppedAt(int at, Func<TagEditService, Task> operation)
    {
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System)) { At = (step, n) => { if (n == at) throw new StepStopped(step); } };
        try
        {
            await operation(Service(steps));
            return false;
        }
        catch (StepStopped)
        {
            // As a restart: what the stopped run held in memory is gone
            TestDatabase.Context.ChangeTracker.Clear();
            return true;
        }
    }

    /// <summary>A start: the recovery, itself stopped at each of its steps in turn until it runs to its end.</summary>
    private async Task Restart()
    {
        for (var at = 1; await StoppedAt(at, s => s.Recover(CancellationToken.None)); at++)
        {
        }
        await Scan();
    }

    /// <summary>Every track and every other file is its old or its new version, byte for byte; ids, playlists, plays are there.</summary>
    private static void OldOrNew(LibraryState now, LibraryState before, LibraryState after, string at)
    {
        Assert.Equal(before.PlaylistRows, now.PlaylistRows);
        Assert.Equal(before.Plays, now.Plays);
        Assert.Equal(before.Tracks.Keys.Order(), now.Tracks.Keys.Order());
        foreach (var (id, track) in now.Tracks)
        {
            bool Same(TrackFile f) => f.Path == track.Path && f.Bytes.AsSpan().SequenceEqual(track.Bytes);
            Assert.True(Same(before.Tracks[id]) || Same(after.Tracks[id]), $"{at}: {track.Path} ({track.Bytes.Length})");
        }
        foreach (var path in before.Others.Keys.Union(after.Others.Keys).Union(now.Others.Keys))
        {
            var ok = now.Others.TryGetValue(path, out var bytes)
                ? (before.Others.TryGetValue(path, out var b) && b.AsSpan().SequenceEqual(bytes)) || (after.Others.TryGetValue(path, out var a) && a.AsSpan().SequenceEqual(bytes))
                : !before.Others.ContainsKey(path) || !after.Others.ContainsKey(path);
            Assert.True(ok, $"{at}: {path}");
        }
    }

    /// <summary>
    /// A power cut before and after every step of an operation (or of its Undo), then a start. After each: every file is
    /// the old or the new version, byte for byte; ids, playlists and plays are there; and Undo works.
    /// </summary>
    private async Task EveryStep(Func<TagEditService, Task> save, bool stopTheUndo)
    {
        var before = await Capture();
        await save(Service());
        var after = await Capture();
        Assert.False(before.SameAs(after), "The operation changes nothing");
        await Service().Undo(_user, CancellationToken.None);
        Assert.True(before.SameAs(await Capture()), $"Undo: {(await Capture()).Describe()}");

        var stops = 0;
        for (var stopped = true; stopped;)
        {
            if (stopTheUndo)
                await save(Service());
            stopped = await StoppedAt(stops + 1, s => stopTheUndo ? s.Undo(_user, CancellationToken.None) : save(s));
            if (stopped)
            {
                stops++;
                await Restart();
            }
            OldOrNew(await Capture(), before, after, $"Stopped at {stops}");
            Assert.Empty(Directory.EnumerateFiles(_root, "*" + TagWriter.TempSuffix, new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));

            if (!(await Capture()).SameAs(before))
                await Service().Undo(_user, CancellationToken.None);
            Assert.True(before.SameAs(await Capture()), $"Undo after a stop at {stops}: {(await Capture()).Describe()}");
        }
        Assert.True(stops > 5, $"Only {stops} steps");
    }

    /// <summary>The album, a playlist of its tracks and a play of each, and a cover image in its folder.</summary>
    private async Task<(TagEditService Service, List<Guid> Ids)> AlbumWithPlaylist()
    {
        var service = await Start(async folder => await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), await TagFixtures.Picture(_root, "yellow")));
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).OrderBy(i => i).ToListAsync();
        var playlist = new Playlist { Id = Guid.NewGuid(), Name = "Kept", Description = "", UserId = _user, Tracks = [] };
        TestDatabase.Context.Playlists.Add(playlist);
        for (var i = 0; i < ids.Count; i++)
        {
            TestDatabase.Context.PlaylistTracks.Add(new PlaylistTrack { Id = Guid.NewGuid(), PlaylistId = playlist.Id, TrackId = ids[i], Position = i });
            TestDatabase.Context.TrackPlays.Add(new TrackPlay { Id = Guid.NewGuid(), UserId = _user, TrackId = ids[i], PlayedAt = DateTime.UtcNow });
        }
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        return (service, ids);
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APowerCutAtEveryStep_LosesNothing(bool stopTheUndo)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (_, ids) = await AlbumWithPlaylist();
        await EveryStep(s => s.Save(_user, ids.Select(id => Change(id, ("title", "Stopped"), ("genre", "Dub"))).ToList(), SaveTarget.Files, CancellationToken.None),
            stopTheUndo);
    }

    [SkippableFact]
    public async Task KeysThatStartWithAnUnderscore_AreRefused()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.Save(_user, [Change(track.Id, ("_cover", "/etc/hostname"))], SaveTarget.Files, CancellationToken.None));
    }

}
