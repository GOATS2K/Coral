using System.Threading.Channels;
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
/// the files and only into Coral, waiting writes, renames and undo keep track ids and follow the rules of the plan.
/// </summary>
[Collection(nameof(DatabaseCollection))]
public class TagEditServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture), IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"coral-tag-edit-{Guid.NewGuid():N}");
    private readonly Guid _user = Guid.NewGuid();
    private readonly PlayingTracks _playing = new();
    private readonly TagSaveProgress _progress = new();

    /// <summary>The one owner of the library's files in a test that has one, as the scan worker is in the server.</summary>
    private Channel<Func<Task>>? _owner;

    /// <summary>Runs work with the owner and waits for it.</summary>
    private async Task Owned(Func<Task> work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await _owner!.Writer.WriteAsync(async () =>
        {
            try
            {
                await work();
                done.SetResult();
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        await done.Task;
    }

    /// <summary>Asks the owner for a scan, as a user or a file event would, and doesn't wait.</summary>
    private void AskForScan() => _owner!.Writer.TryWrite(Scan);

    /// <summary>The user's save progress when the save asked for its scan: every file done.</summary>
    internal SaveProgressDto? ProgressAtRefresh { get; private set; }
    private readonly TagWriteQueue _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private MusicLibrary _library = null!;
    private TagUndoStore _undo = null!;

    public void Dispose()
    {
        _stop.Cancel();
        if (Directory.Exists(_root + "-away"))
            Directory.Delete(_root + "-away", recursive: true);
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
            // With an owner (the scan worker in the server), the scan runs there: never beside the tag editor's work
            if (tests._owner != null)
                await tests.Owned(() => ScanFiles(trackIds, cancellationToken));
            else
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
        var own = new OwnChanges(TimeProvider.System);
        return new TagEditService(TestDatabase.Context,
            new TagWriter(NullLogger<TagWriter>.Instance),
            _queue, _playing, new ScanNow(this), _undo, steps ?? new TagSteps(_undo, own), own,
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

    /// <summary>A cover for a file another program holds open: no "not saved", it waits and is written when free.</summary>
    [SkippableFact]
    public async Task ACoverForAFileInUse_Waits_AndIsWrittenWhenFree()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var service = await Start();
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).ToListAsync();
        var held = await TrackById(ids[0]);
        var blue = await TagFixtures.Picture(_root, "blue");

        TagsSaveResultDto result;
        // .NET holds FileShare.None with a lock other .NET opens honour, on every system
        await using (new FileStream(held.AudioFile.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            result = await service.SaveCover(_user, ids, blue, SaveTarget.Files, CancellationToken.None);

        Assert.DoesNotContain(result.Results, r => r.Outcome == FileOutcome.NotSaved);
        Assert.Equal(FileOutcome.Waiting, result.Results.Single(r => r.TrackId == held.Id).Outcome);
        Assert.Equal(ids.Count, result.Saved);

        await service.WriteWaiting(null, CancellationToken.None);
        var pictures = TagWriter.Read(held.AudioFile.FilePath)!.Pictures;
        Assert.Contains(pictures, p => p.Data.AsSpan().SequenceEqual(blue));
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
    public async Task Rename_KeepsTheTrack_MovesTheCover_AndUndoBringsTheNamesBack()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).ToListAsync();
        var folder = Path.Combine(_root, "Neptune - Discovery");
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.nfo"), "made up");
        var hadCover = AlbumArtworkSource.FolderImage(folder) != null;

        var preview = await service.PreviewRename(new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None);
        Assert.Null(preview.Error);
        Assert.False(preview.CueFiles);
        // A .cue file in the folder: the preview says the rename leaves it as it is, and it stays
        await File.WriteAllTextAsync(Path.Combine(folder, "album.cue"), "made up");
        Assert.True((await service.PreviewRename(new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None)).CueFiles);
        await service.Rename(_user, new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None);

        var moved = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync();
        Assert.Equal(ids.Count, moved.Count);
        Assert.All(moved, t => Assert.True(File.Exists(t.AudioFile.FilePath)));
        var newFolder = Path.GetDirectoryName(moved[0].AudioFile.FilePath)!;
        Assert.Equal("Neptune - Discovery (2022)", Path.GetFileName(newFolder));
        Assert.Equal(hadCover, AlbumArtworkSource.FolderImage(newFolder) != null);
        // The other files stay, and so does their folder
        Assert.True(File.Exists(Path.Combine(folder, "notes.nfo")));
        Assert.Equal("made up", await File.ReadAllTextAsync(Path.Combine(folder, "album.cue")));

        await service.Undo(_user, CancellationToken.None);
        var back = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync();
        Assert.All(back, t => Assert.Equal(folder, Path.GetDirectoryName(t.AudioFile.FilePath)));
        Assert.All(back, t => Assert.True(File.Exists(t.AudioFile.FilePath)));
        Assert.False(Directory.Exists(newFolder));
    }

    [SkippableFact]
    public async Task Rename_RefusesANameAnotherFileHas()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        var folder = Path.GetDirectoryName(track.AudioFile.FilePath)!;
        await File.WriteAllTextAsync(Path.Combine(folder, "taken.flac"), "another file");

        var preview = await service.PreviewRename(new RenameRequestDto([track.Id], "taken"), CancellationToken.None);

        Assert.Equal(RenamePlanner.SameName, preview.Error);
        await Assert.ThrowsAsync<ArgumentException>(() => service.Rename(_user, new RenameRequestDto([track.Id], "taken"), CancellationToken.None));
        Assert.Equal("another file", await File.ReadAllTextAsync(Path.Combine(folder, "taken.flac")));
    }

    [SkippableFact]
    public async Task AWavFile_SaysItCanOnlyBeSavedInCoral()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async album => File.Move(await TagFixtures.Wav(album), Path.Combine(album, "Tone.wav")));
        var wav = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).FirstAsync(t => t.AudioFile.FilePath.EndsWith("Tone.wav"));

        var tags = (await service.GetTags(wav.Id, CancellationToken.None))!;
        Assert.False(tags.Writable);
        Assert.Equal("WAV files can only be saved in Coral.", tags.NotWritable);
        // A number the file doesn't have is empty, never 0
        Assert.DoesNotContain(tags.Tags, t => t.Key is "track" or "tracktotal" or "disc" or "disctotal" && t.Value == "0");

        var result = await service.Save(_user, [Change(wav.Id, ("genre", "Dub"))], SaveTarget.Files, CancellationToken.None);
        var file = Assert.Single(result.Results);
        Assert.Equal("WAV files can only be saved in Coral.", file.Reason);
        Assert.True(file.CanSaveInCoral);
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
    public async Task FromNames_ReadsWithFindAndReplaceAndCase()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");

        var preview = await service.FromNames(new FromNamesRequestDto([track.Id], "{track} - {artist} - {title}",
            [new TextSwapDto("gallileo", "galileo")], NameCase.Upper), CancellationToken.None);

        var file = Assert.Single(preview.Files);
        Assert.Equal(["TRACK", "ARTIST", "TITLE"], preview.Names);
        Assert.Equal("GALILEO", file.Values![2]);
        Assert.Equal("GALILEO", file.Changes["title"]);
        Assert.False(file.Changes.ContainsKey("track"));
    }

    [SkippableFact]
    public async Task WaitingCover_SurvivesALaterSaveAndUndo_AndIsWrittenWhenFree()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var service = await Start();
        var first = await Track("Gallileo");
        var other = await Track("Urbain");
        var blue = await TagFixtures.Picture(_root, "blue");
        _playing.Update([first.Id]);

        var waiting = await service.SaveCover(_user, [first.Id], blue, Dto.Models.SaveTarget.Files, CancellationToken.None);
        Assert.Equal(FileOutcome.Waiting, Assert.Single(waiting.Results).Outcome);
        // A later cover save and its undo clear the undo folder; the waiting picture is kept elsewhere
        await service.SaveCover(_user, [other.Id], await TagFixtures.Picture(_root, "green"), Dto.Models.SaveTarget.Files, CancellationToken.None);
        await service.Undo(_user, CancellationToken.None);

        _playing.Update([]);
        await service.WriteWaiting(null, CancellationToken.None);

        var cover = FlacPictureOf(first.AudioFile.FilePath);
        Assert.Equal(blue, cover);
    }

    private static byte[]? FlacPictureOf(string path)
    {
        var read = TagWriter.Read(path)!;
        return read.Pictures.FirstOrDefault(p => p.Type == 3)?.Data;
    }

    [SkippableFact]
    public async Task APictureOver50Megapixels_IsRefused()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var service = await Start();
        var track = await Track("Gallileo");
        var huge = await TagFixtures.Picture(_root, "blue", "8000x6400");

        var e = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveCover(_user, [track.Id], huge, Dto.Models.SaveTarget.Coral, CancellationToken.None));
        Assert.Equal(TagEditService.TooLarge, e.Message);
    }

    [SkippableFact]
    public async Task CoverOnlyInCoral_CanBeUndone()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var service = await Start();
        var track = await Track("Gallileo");
        var before = await TestDatabase.Context.Artworks.AsNoTracking().Where(a => a.AlbumId == track.AlbumId).Select(a => a.Paths.Count).ToListAsync();

        var result = await service.SaveCover(_user, [track.Id], await TagFixtures.Picture(_root, "blue"), Dto.Models.SaveTarget.Coral, CancellationToken.None);
        Assert.True(result.CanUndo);
        Assert.True(await TestDatabase.Context.Artworks.AnyAsync(a => a.AlbumId == track.AlbumId && a.CoralOnly));

        await service.Undo(_user, CancellationToken.None);

        Assert.False(await TestDatabase.Context.Artworks.AnyAsync(a => a.AlbumId == track.AlbumId && a.CoralOnly));
        Assert.Equal(before.Count, await TestDatabase.Context.Artworks.CountAsync(a => a.AlbumId == track.AlbumId));
    }

    [SkippableFact]
    public async Task Undo_OfARenameThatWaits_DropsIt()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        TestDatabase.Context.PendingRenames.Add(new PendingRename { TrackId = track.Id, TargetPath = track.AudioFile.FilePath + ".new.flac" });
        await TestDatabase.Context.SaveChangesAsync();
        var record = _undo.Begin(_user, "rename");
        record.PendingRenames.Add(track.Id);
        record.Finished = true;
        _undo.Save(_user, record);

        await service.Undo(_user, CancellationToken.None);
        await service.WriteWaiting(null, CancellationToken.None);

        Assert.False(await TestDatabase.Context.PendingRenames.AnyAsync());
        Assert.True(File.Exists(track.AudioFile.FilePath));
    }

    /// <summary>A rename that waited (Windows, a playing file) and ran later is in its save's Undo: it moves back.</summary>
    [SkippableFact]
    public async Task Undo_OfARenameThatWaitedAndRan_MovesItBack()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        var from = track.AudioFile.FilePath;
        var folder = Path.Combine(_root, "Moved Later");
        var to = Path.Combine(folder, "01 Gallileo.flac");
        // As the rename leaves it when the file is playing: the move planned, not done, and a waiting row
        TestDatabase.Context.PendingRenames.Add(new PendingRename { TrackId = track.Id, TargetPath = to });
        await TestDatabase.Context.SaveChangesAsync();
        var record = _undo.Begin(_user, "rename");
        record.Steps.Add(new TagStep { Kind = TagStepKind.Move, Path = from, Target = to, TrackId = track.Id, Old = FileProof.Of(from), New = FileProof.Of(from) });
        record.PendingRenames.Add(track.Id);
        // As a rename leaves it: finished, with the move planned for when the file is free
        record.Finished = true;
        _undo.Save(_user, record);

        await service.WriteWaiting(null, CancellationToken.None);
        Assert.True(File.Exists(to));
        Assert.Equal(to, (await TrackById(track.Id)).AudioFile.FilePath);

        var undone = (await service.Undo(_user, CancellationToken.None))!;

        Assert.All(undone.Results, r => Assert.Equal(FileOutcome.Saved, r.Outcome));
        Assert.True(File.Exists(from));
        Assert.False(File.Exists(to));
        Assert.False(Directory.Exists(folder));
        Assert.Equal(from, (await TrackById(track.Id)).AudioFile.FilePath);
    }

    // MARK: Nothing is ever lost (QA of cd2b87d)

    [SkippableFact]
    public async Task Undo_GivesBackTheFileByteForByte_RepeatedFieldsTwoNamesTwoCovers()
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

        // A cover over two front covers, then Undo: both come back with their descriptions
        await service.SaveCover(_user, [track.Id], await TagFixtures.Picture(_root, "blue"), SaveTarget.Files, CancellationToken.None);
        Assert.Single(TagWriter.Read(mp3)!.Pictures);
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
        await service.SaveCover(_user, [track.Id], await TagFixtures.Picture(_root, "blue"), SaveTarget.Files, CancellationToken.None);
        var saved = await File.ReadAllBytesAsync(track.AudioFile.FilePath);
        foreach (var kept in Directory.EnumerateFiles(Path.Combine(_root, ".undo"), "*.tag", SearchOption.AllDirectories))
            File.Delete(kept);

        var result = await service.Undo(_user, CancellationToken.None);

        Assert.Equal(saved, await File.ReadAllBytesAsync(track.AudioFile.FilePath));
        Assert.Equal(TagEditService.ChangedSinceSave, Assert.Single(result!.Results).Reason);
        Assert.NotEmpty(TagWriter.Read(track.AudioFile.FilePath)!.Pictures);
    }

    [SkippableFact]
    public async Task CoverToFolder_NeverOverwritesAnImage_AndUndoBringsBothBack()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        string folder = "";
        byte[] jpg = [], png = [];
        var service = await Start(async f =>
        {
            folder = f;
            foreach (var image in Directory.GetFiles(f, "*.jpg"))
                File.Delete(image);
            jpg = await TagFixtures.Picture(_root, "yellow");
            png = await TagFixtures.Picture(_root, "purple");
            await File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), jpg);
            await File.WriteAllBytesAsync(Path.Combine(f, "cover.png"), png);
        });
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).ToListAsync();
        var blue = await TagFixtures.Picture(_root, "blue");

        await service.SaveCover(_user, ids, blue, SaveTarget.Folder, CancellationToken.None);
        Assert.Equal(blue, await File.ReadAllBytesAsync(Path.Combine(folder, "cover.png")));

        await service.Undo(_user, CancellationToken.None);
        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(folder, "cover.png")));
        Assert.Equal(jpg, await File.ReadAllBytesAsync(Path.Combine(folder, "cover.jpg")));
    }

    // MARK: Coral deletes, hides or replaces a file only when it can prove it is its own write in a save that isn't finished

    /// <summary>A rename cut off with a file at both ends: Coral can't prove which is its own, so both stay.</summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARenameCutOff_WithAFileAtBothEnds_KeepsBoth(bool sameContent)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        var from = track.AudioFile.FilePath;
        var to = Path.Combine(_root, "Elsewhere", "01 Gallileo.flac");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        var bytes = await File.ReadAllBytesAsync(from);
        var other = sameContent ? bytes : bytes[..(bytes.Length / 2)];
        await File.WriteAllBytesAsync(to, other);
        var record = _undo.Begin(_user, "rename");
        record.Steps.Add(new TagStep { Kind = TagStepKind.Move, Path = from, Target = to, TrackId = track.Id, Old = FileProof.Of(from), New = FileProof.Of(from) });
        _undo.Save(_user, record);

        await service.Recover(CancellationToken.None);

        Assert.Equal(bytes, await File.ReadAllBytesAsync(from));
        Assert.Equal(other, await File.ReadAllBytesAsync(to));
        Assert.Equal(from, (await TrackById(track.Id)).AudioFile.FilePath);
        Assert.True(_undo.Last(_user) is null or { Finished: true });
    }

    /// <summary>
    /// After a finished rename, the old names are taken again (the same content, other content, a new cover.jpg), then
    /// a restart: every file is still there, with its bytes.
    /// </summary>
    [SkippableFact]
    public async Task AfterAFinishedRename_FilesAtTheOldNames_SurviveARestart()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var folder = Path.Combine(_root, "Neptune - Discovery");
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).ToListAsync();
        var before = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync();
        await service.Rename(_user, new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None);
        var moved = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync();
        var newFolder = Path.GetDirectoryName(moved[0].AudioFile.FilePath)!;
        Assert.True(_undo.Last(_user)!.Finished);

        // The old names again: the first with the same bytes (a backup), the others with other bytes, and a new cover
        Directory.CreateDirectory(folder);
        var expected = new Dictionary<string, byte[]>();
        for (var i = 0; i < before.Count; i++)
        {
            var now = moved.Single(t => t.Id == before[i].Id).AudioFile.FilePath;
            var bytes = await File.ReadAllBytesAsync(now);
            expected[now] = bytes;
            expected[before[i].AudioFile.FilePath] = i == 0 ? bytes : [.. bytes.Take(bytes.Length / 2)];
        }
        foreach (var (path, bytes) in expected.Where(e => e.Key.StartsWith(folder + Path.DirectorySeparatorChar)))
            await File.WriteAllBytesAsync(path, bytes);
        expected[Path.Combine(folder, "cover.jpg")] = await TagFixtures.Picture(_root, "red");
        await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), expected[Path.Combine(folder, "cover.jpg")]);
        foreach (var image in Directory.EnumerateFiles(newFolder).Where(f => !DirectoryScanner.IsAudioPath(f)))
            expected[image] = await File.ReadAllBytesAsync(image);

        // A restart
        await Service().Recover(CancellationToken.None);

        foreach (var (path, bytes) in expected)
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.EnumerateFiles(_root, "*" + TagWriter.TempSuffix, new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));
        var after = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync();
        Assert.All(after, t => Assert.Equal(moved.Single(m => m.Id == t.Id).AudioFile.FilePath, t.AudioFile.FilePath));
    }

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

    /// <summary>
    /// Undo of a rename while another file has taken an old name: that file stays, the move is kept, and once the name
    /// is free a second Undo moves the file back. A file another program wrote at the new name is never moved.
    /// </summary>
    [SkippableFact]
    public async Task UndoOfARename_LeavesOtherFiles_AndCanBeTriedAgain()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).OrderBy(i => i).ToListAsync();
        var before = (await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync())
            .OrderBy(t => t.Id).ToList();
        await service.Rename(_user, new RenameRequestDto(ids, "{track} {title} (renamed)"), CancellationToken.None);
        var moved = (await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync())
            .OrderBy(t => t.Id).ToList();
        // The first old name is taken; the second file is changed by another program
        await File.WriteAllTextAsync(before[0].AudioFile.FilePath, "somebody's");
        await File.AppendAllTextAsync(moved[1].AudioFile.FilePath, "x");
        var changed = await File.ReadAllBytesAsync(moved[1].AudioFile.FilePath);

        var first = (await service.Undo(_user, CancellationToken.None))!;

        Assert.All(first.Results, r => Assert.Equal(FileOutcome.NotSaved, r.Outcome));
        Assert.Equal("somebody's", await File.ReadAllTextAsync(before[0].AudioFile.FilePath));
        Assert.Equal(changed, await File.ReadAllBytesAsync(moved[1].AudioFile.FilePath));
        Assert.True(File.Exists(moved[0].AudioFile.FilePath));

        File.Delete(before[0].AudioFile.FilePath);
        var second = (await service.Undo(_user, CancellationToken.None))!;

        Assert.Equal(FileOutcome.Saved, Assert.Single(second.Results, r => r.TrackId == ids[0]).Outcome);
        Assert.True(File.Exists(before[0].AudioFile.FilePath));
        Assert.Equal(changed, await File.ReadAllBytesAsync(moved[1].AudioFile.FilePath));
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

    /// <summary>A folder cover where Coral may not make files: every track says why, and nothing is lost.</summary>
    [SkippableFact]
    public async Task AFolderCoverWhereCoralMayNotWrite_SaysSo()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(System.OperatingSystem.IsWindows(), "The test locks the folder with a Unix file mode");
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        string folder = "";
        var service = await Start(async f =>
        {
            folder = f;
            await File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), await TagFixtures.Picture(_root, "yellow"));
        });
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).ToListAsync();
        var old = await File.ReadAllBytesAsync(Path.Combine(folder, "cover.jpg"));
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var result = await service.SaveCover(_user, ids, await TagFixtures.Picture(_root, "blue"), SaveTarget.Folder, CancellationToken.None);

            Assert.All(result.Results, r => Assert.Equal(TagEditService.NoAccessReason, r.Reason));
            Assert.Equal(old, await File.ReadAllBytesAsync(Path.Combine(folder, "cover.jpg")));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// A scan asked for before, during and after a rename of 200 files, and during its Undo, 20 times: one owner runs
    /// them in turn, so every id, play and playlist row stays, and every track's file is where the library says.
    /// </summary>
    [SkippableFact]
    public async Task ScansAroundARenameOf200FilesAndItsUndo_KeepEveryTrack()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            var source = Directory.GetFiles(folder, "*.flac")[0];
            var writer = new TagWriter(NullLogger<TagWriter>.Instance);
            for (var i = 3; i <= 200; i++)
            {
                var copy = Path.Combine(folder, $"{i:D3} - Copy {i}.flac");
                File.Copy(source, copy);
                await writer.WriteAsync(copy, new TagChanges(new Dictionary<string, string?> { ["title"] = $"Copy {i}", ["track"] = $"{i}" }), null, CancellationToken.None);
            }
        });
        var ids = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == _library.Id).Select(t => t.Id).ToListAsync();
        Assert.Equal(200, ids.Count);
        var playlist = new Playlist { Id = Guid.NewGuid(), Name = "Kept", Description = "", UserId = _user, Tracks = [] };
        TestDatabase.Context.Playlists.Add(playlist);
        for (var i = 0; i < ids.Count; i++)
        {
            TestDatabase.Context.PlaylistTracks.Add(new PlaylistTrack { Id = Guid.NewGuid(), PlaylistId = playlist.Id, TrackId = ids[i], Position = i });
            TestDatabase.Context.TrackPlays.Add(new TrackPlay { Id = Guid.NewGuid(), UserId = _user, TrackId = ids[i], PlayedAt = DateTime.UtcNow });
        }
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        _owner = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
        Exception? failed = null;
        var owner = Task.Run(async () =>
        {
            await foreach (var job in _owner.Reader.ReadAllAsync())
            {
                try
                {
                    await job();
                }
                catch (Exception e)
                {
                    // Kept to fail the test, and the owner goes on so nothing waits for ever
                    failed ??= e;
                }
            }
        });
        _queue.Owner = work => _owner.Writer.WriteAsync(() => work(CancellationToken.None));
        try
        {
            for (var round = 0; round < 20; round++)
            {
                var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System))
                {
                    // Scans asked for while it runs, at many of its steps
                    At = (_, n) => { if (n % 97 == 0) AskForScan(); },
                };
                AskForScan();
                if (round % 2 == 0)
                    await Service(steps).Rename(_user, new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None);
                else
                    await Service(steps).Undo(_user, CancellationToken.None);
                AskForScan();
                await Owned(() => Task.CompletedTask);
                Assert.Null(failed);

                await Owned(async () =>
                {
                    TestDatabase.Context.ChangeTracker.Clear();
                    var now = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync();
                    Assert.Equal(200, now.Count);
                    Assert.All(now, t => Assert.True(File.Exists(t.AudioFile.FilePath), $"Round {round}: {t.AudioFile.FilePath}"));
                    Assert.Equal(200, await TestDatabase.Context.PlaylistTracks.CountAsync(p => p.PlaylistId == playlist.Id && ids.Contains(p.TrackId)));
                    Assert.Equal(200, await TestDatabase.Context.TrackPlays.CountAsync(p => ids.Contains(p.TrackId)));
                    Assert.Equal(200, await TestDatabase.Context.Tracks.CountAsync(t => t.AudioFile.LibraryId == _library.Id));
                });
            }
        }
        finally
        {
            _queue.Owner = null;
            _owner.Writer.Complete();
            await owner;
            _owner = null;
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
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var (service, ids) = await AlbumWithPlaylist();
        await service.SaveCover(_user, ids, null, SaveTarget.Folder, CancellationToken.None);
        var record = Path.Combine(_root, ".undo", $"{_user}.json");
        var text = await File.ReadAllBytesAsync(record);
        await File.WriteAllBytesAsync(record, zeros ? new byte[text.Length] : text[..(text.Length / 2)]);
        var kept = Directory.EnumerateFiles(Path.Combine(_root, ".undo"), "*.jpg", SearchOption.AllDirectories).ToList();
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

    // MARK: Every step stopped (the user's test after QA of 04299b3)

    /// <summary>A track's file: where the library says it is, and its bytes.</summary>
    private sealed record TrackFile(string Path, byte[] Bytes);

    /// <summary>The library as a user sees it: each track's file, every other file in the music folder, playlists and plays.</summary>
    private sealed record LibraryState(Dictionary<Guid, TrackFile> Tracks, Dictionary<string, byte[]> Others, int PlaylistRows, int Plays, string Covers)
    {
        public bool SameAs(LibraryState other) =>
            Tracks.Count == other.Tracks.Count && PlaylistRows == other.PlaylistRows && Plays == other.Plays && Covers == other.Covers
            && Tracks.All(t => other.Tracks.TryGetValue(t.Key, out var o) && o.Path == t.Value.Path && o.Bytes.AsSpan().SequenceEqual(t.Value.Bytes))
            && Others.Count == other.Others.Count
            && Others.All(f => other.Others.TryGetValue(f.Key, out var o) && o.AsSpan().SequenceEqual(f.Value));

        public string Describe() =>
            string.Join(", ", Tracks.Values.Select(t => $"{Path.GetFileName(t.Path)}:{t.Bytes.Length}").Concat(Others.Select(f => $"{Path.GetFileName(f.Key)}:{f.Value.Length}")));
    }

    /// <param name="covers">Also each album's cover in Coral (a scan picks the files' own again after other changes).</param>
    private async Task<LibraryState> Capture(bool covers = false)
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
        // Each album's cover in Coral: whether it is only in Coral, and its picture's files
        var albums = tracks.Select(t => t.AlbumId).Distinct().ToList();
        var coverRows = (await TestDatabase.Context.Artworks.AsNoTracking().Where(a => albums.Contains(a.AlbumId)).ToListAsync())
            .Select(a => $"{a.AlbumId}:{a.CoralOnly}:{string.Join(",", a.Paths.Select(p => File.Exists(p.Path) ? new FileInfo(p.Path).Length : -1).Order())}")
            .Order();
        return new LibraryState(files, others, await TestDatabase.Context.PlaylistTracks.CountAsync(p => ids.Contains(p.TrackId)),
            await TestDatabase.Context.TrackPlays.CountAsync(p => ids.Contains(p.TrackId)), covers ? string.Join("|", coverRows) : "");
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

    /// <summary>
    /// Stops an operation (or its Undo) before and after every single step, then starts again. After each: every file
    /// is the old or the new version, byte for byte; ids, playlists and plays are there; and Undo works.
    /// </summary>
    /// <summary>What happens at a step: a power cut, the step fails, the journal can't be written from then on, or the
    /// music folder goes away (a drive, a NAS).</summary>
    public enum Fault
    {
        Stop,
        Fail,
        JournalBroken,
        FolderAway,
    }

    private string Away => _root + "-away";

    /// <summary>Everything in the music folder but Coral's store goes away, as a drive that is unplugged.</summary>
    private void MusicAway()
    {
        Directory.CreateDirectory(Away);
        foreach (var dir in Directory.EnumerateDirectories(_root).Where(d => Path.GetFileName(d) != ".undo"))
            Directory.Move(dir, Path.Combine(Away, Path.GetFileName(dir)));
    }

    private void MusicBack()
    {
        if (!Directory.Exists(Away))
            return;
        foreach (var dir in Directory.EnumerateDirectories(Away))
            Directory.Move(dir, Path.Combine(_root, Path.GetFileName(dir)));
        Directory.Delete(Away);
    }

    /// <summary>Every track and every other file is its old or its new version, byte for byte; ids, playlists, plays are there.</summary>
    private static void OldOrNew(LibraryState now, LibraryState before, LibraryState after, string at)
    {
        Assert.True(now.Covers == before.Covers || now.Covers == after.Covers, $"{at}: covers {now.Covers}");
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
    /// Every step of an operation (or of its Undo) gets the fault, before and after it. After each: every file is the
    /// old or the new version, byte for byte; ids, playlists and plays are there; and Undo works.
    /// </summary>
    private async Task EveryStep(Func<TagEditService, Task> save, bool stopTheUndo, Fault fault, bool covers = false)
    {
        var before = await Capture(covers);
        await save(Service());
        var after = await Capture(covers);
        Assert.False(before.SameAs(after), "The operation changes nothing");
        await Service().Undo(_user, CancellationToken.None);
        Assert.True(before.SameAs(await Capture(covers)), $"Undo: {(await Capture(covers)).Describe()}");

        var hits = 0;
        for (var at = 1; at < 5000; at++)
        {
            if (stopTheUndo)
                await save(Service());
            var hit = false;
            var journalBroken = false;
            var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System))
            {
                At = (step, n) =>
                {
                    if (n == at)
                    {
                        hit = true;
                        switch (fault)
                        {
                            case Fault.Stop:
                                throw new StepStopped(step);
                            case Fault.Fail:
                                throw new IOException("This step fails");
                            case Fault.JournalBroken:
                                journalBroken = true;
                                break;
                            case Fault.FolderAway:
                                MusicAway();
                                break;
                        }
                    }
                    if (journalBroken && step == "journal")
                        throw new IOException("The journal can't be written");
                },
            };
            try
            {
                var service = Service(steps);
                await (stopTheUndo ? service.Undo(_user, CancellationToken.None) : save(service));
            }
            catch (Exception e) when (e is StepStopped or TagEditException)
            {
                TestDatabase.Context.ChangeTracker.Clear();
            }
            if (hit)
                hits++;
            var where = $"{fault} at {at}";
            switch (fault)
            {
                case Fault.Stop when hit:
                    await Restart();
                    break;
                case Fault.JournalBroken when hit:
                    // The journal works again: the next change of the user first finishes the one that wasn't done
                    journalBroken = false;
                    await Service().Undo(_user, CancellationToken.None);
                    break;
                case Fault.FolderAway when hit:
                    // While it is away a start leaves the operation unfinished, and no track loses its id
                    await Restart();
                    var away = await Capture(covers);
                    Assert.Equal(before.Tracks.Keys.Order(), away.Tracks.Keys.Order());
                    Assert.Equal(before.PlaylistRows, away.PlaylistRows);
                    MusicBack();
                    await Restart();
                    break;
            }
            OldOrNew(await Capture(covers), before, after, where);
            Assert.Empty(Directory.EnumerateFiles(_root, "*" + TagWriter.TempSuffix, new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }));

            // Undo works
            if (!(await Capture(covers)).SameAs(before))
                await Service().Undo(_user, CancellationToken.None);
            Assert.True(before.SameAs(await Capture(covers)), $"Undo after {where}: {(await Capture(covers)).Describe()}");
            if (!hit)
                break;
        }
        Assert.True(hits > 5, $"Only {hits} steps");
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

    /// <summary>
    /// A rename stopped at every step, and before the start the old names are taken again (as from a backup): every
    /// track keeps its id, playlist row and play, its file is at its old or new name with its bytes, the other files
    /// keep theirs, and once they are gone Undo brings everything back.
    /// </summary>
    [SkippableFact]
    public async Task EveryStep_Rename_WithTheOldNamesTakenAgain()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (_, ids) = await AlbumWithPlaylist();
        Task Rename(TagEditService s) => s.Rename(_user, new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None);
        var before = await Capture();
        await Rename(Service());
        var after = await Capture();
        await Service().Undo(_user, CancellationToken.None);

        var stops = 0;
        for (var at = 1; at < 5000; at++)
        {
            var stopped = await StoppedAt(at, Rename);
            var taken = new Dictionary<string, byte[]>();
            foreach (var (id, file) in before.Tracks.Where(t => !File.Exists(t.Value.Path)))
            {
                taken[file.Path] = System.Text.Encoding.UTF8.GetBytes($"somebody's {id}");
                Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
                await File.WriteAllBytesAsync(file.Path, taken[file.Path]);
            }
            if (stopped)
            {
                stops++;
                await Restart();
            }
            var now = await Capture();
            Assert.Equal(before.PlaylistRows, now.PlaylistRows);
            Assert.Equal(before.Plays, now.Plays);
            foreach (var (id, file) in before.Tracks)
            {
                var track = Assert.Contains(id, now.Tracks);
                Assert.True(track.Path == file.Path || track.Path == after.Tracks[id].Path, $"Stopped at {at}: {track.Path}");
                Assert.Equal(file.Bytes, track.Bytes);
            }
            foreach (var (path, bytes) in taken)
                Assert.Equal(bytes, await File.ReadAllBytesAsync(path));

            // Once the other files are gone, Undo brings everything back
            foreach (var path in taken.Keys)
                File.Delete(path);
            if (!(await Capture()).SameAs(before))
                await Service().Undo(_user, CancellationToken.None);
            Assert.True(before.SameAs(await Capture()), $"Undo after a stop at {at}: {(await Capture()).Describe()}");
            if (!stopped)
                break;
        }
        Assert.True(stops > 5, $"Only {stops} stops");
    }

    public static TheoryData<bool, Fault> Faults()
    {
        var data = new TheoryData<bool, Fault>();
        foreach (var fault in Enum.GetValues<Fault>())
        {
            data.Add(false, fault);
            data.Add(true, fault);
        }
        return data;
    }

    [SkippableTheory]
    [MemberData(nameof(Faults))]
    public async Task EveryStep_TagSave(bool stopTheUndo, Fault fault)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (_, ids) = await AlbumWithPlaylist();
        await EveryStep(s => s.Save(_user, ids.Select(id => Change(id, ("title", "Stopped"), ("genre", "Dub"))).ToList(), SaveTarget.Files, CancellationToken.None),
            stopTheUndo, fault);
    }

    [SkippableTheory]
    [MemberData(nameof(Faults))]
    public async Task EveryStep_FileCover(bool stopTheUndo, Fault fault)
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var (_, ids) = await AlbumWithPlaylist();
        var blue = await TagFixtures.Picture(_root, "blue");
        await EveryStep(s => s.SaveCover(_user, ids, blue, SaveTarget.Files, CancellationToken.None), stopTheUndo, fault);
    }

    [SkippableTheory]
    [MemberData(nameof(Faults))]
    public async Task EveryStep_CoralCover(bool stopTheUndo, Fault fault)
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var (_, ids) = await AlbumWithPlaylist();
        var blue = await TagFixtures.Picture(_root, "blue", "64x64");
        await EveryStep(s => s.SaveCover(_user, ids, blue, SaveTarget.Coral, CancellationToken.None), stopTheUndo, fault, covers: true);
    }

    [SkippableTheory]
    [MemberData(nameof(Faults))]
    public async Task EveryStep_FolderCoverSave(bool stopTheUndo, Fault fault)
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var (_, ids) = await AlbumWithPlaylist();
        var blue = await TagFixtures.Picture(_root, "blue");
        await EveryStep(s => s.SaveCover(_user, ids, blue, SaveTarget.Folder, CancellationToken.None), stopTheUndo, fault);
    }

    [SkippableTheory]
    [MemberData(nameof(Faults))]
    public async Task EveryStep_FolderCoverRemove(bool stopTheUndo, Fault fault)
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(ArtworkImage.Unavailable != null, "Needs the image library");
        var (_, ids) = await AlbumWithPlaylist();
        await EveryStep(s => s.SaveCover(_user, ids, null, SaveTarget.Folder, CancellationToken.None), stopTheUndo, fault);
    }

    [SkippableTheory]
    [MemberData(nameof(Faults))]
    public async Task EveryStep_Rename(bool stopTheUndo, Fault fault)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (_, ids) = await AlbumWithPlaylist();
        await EveryStep(s => s.Rename(_user, new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None),
            stopTheUndo, fault);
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

    [SkippableFact]
    public async Task ABadWaitingRow_NeverStopsTheOtherWaitingWrites()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var first = await Track("Gallileo");
        var second = await Track("Urbain");
        TestDatabase.Context.TagOverrides.Add(new TagOverride { TrackId = first.Id, Key = TagEditService.CoverKey, Value = "not an id", WritePending = true });
        await TestDatabase.Context.SaveChangesAsync();
        _playing.Update([second.Id]);
        await service.Save(_user, [Change(second.Id, ("title", "Urbain (Waited)"))], SaveTarget.Files, CancellationToken.None);

        _playing.Update([]);
        await service.WriteWaiting(null, CancellationToken.None);

        Assert.Equal("Urbain (Waited)", TagWriter.Read(second.AudioFile.FilePath)!["title"]);
        Assert.False(await TestDatabase.Context.TagOverrides.AnyAsync(o => o.WritePending));
    }
}
