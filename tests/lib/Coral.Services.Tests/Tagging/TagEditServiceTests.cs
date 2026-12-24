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
    private readonly TagWriteQueue _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private MusicLibrary _library = null!;
    private TagUndoStore _undo = null!;

    public void Dispose()
    {
        _stop.Cancel();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>Re-reads the changed files as the server's scan would, at once.</summary>
    private sealed class ScanNow(TagEditServiceTests tests) : ILibraryRefresh
    {
        public async Task Refresh(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken, bool wait = true)
        {
            var context = tests.TestDatabase.Context;
            var files = await context.Tracks.Where(t => trackIds.Contains(t.Id)).Select(t => t.AudioFileId).ToListAsync(cancellationToken);
            await context.AudioFiles.Where(f => files.Contains(f.Id))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue), cancellationToken);
            await tests.Scan();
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

    private async Task<TagEditService> Start()
    {
        var album = Path.Combine(_root, "Neptune - Discovery");
        Directory.CreateDirectory(album);
        foreach (var file in Directory.GetFiles(TestDataRepository.GetTestFolder("Neptune - Discovery - 2022 - FLAC")))
            File.Copy(file, Path.Combine(album, Path.GetFileName(file)));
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
        return new TagEditService(TestDatabase.Context,
            new TagWriter(Path.Combine(_root, ".journal"), new FfmpegAudioHash(), NullLogger<TagWriter>.Instance),
            _queue, _playing, new ScanNow(this), _undo, new OwnChanges(TimeProvider.System),
            NullLogger<TagEditService>.Instance);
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
    public async Task WaitingFile_ChangedByAnotherApp_KeepsItsChanges_AndItsValueOfTheSameTag()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var track = await Track("Gallileo");
        _playing.Update([track.Id]);
        await service.Save(_user, [Change(track.Id, ("title", "Coral's title"), ("genre", "Ambient"))], SaveTarget.Files, CancellationToken.None);

        // Another app changes the title and the album while Coral waits
        var other = new TagWriter(Path.Combine(_root, ".other"), new FfmpegAudioHash(), NullLogger<TagWriter>.Instance);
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
        await service.Rename(_user, new RenameRequestDto(ids, "{albumartist} - {album} ({year})/{track} {title}"), CancellationToken.None);

        var moved = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Where(t => ids.Contains(t.Id)).ToListAsync();
        Assert.Equal(ids.Count, moved.Count);
        Assert.All(moved, t => Assert.True(File.Exists(t.AudioFile.FilePath)));
        var newFolder = Path.GetDirectoryName(moved[0].AudioFile.FilePath)!;
        Assert.Equal("Neptune - Discovery (2022)", Path.GetFileName(newFolder));
        Assert.Equal(hadCover, AlbumArtworkSource.FolderImage(newFolder) != null);
        // The other file stays, and so does its folder
        Assert.True(File.Exists(Path.Combine(folder, "notes.nfo")));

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
        _undo.Save(_user, new UndoRecord("rename", DateTime.UtcNow, [], [], [], [], null, []) { PendingRenames = [track.Id] });

        await service.Undo(_user, CancellationToken.None);
        await service.WriteWaiting(null, CancellationToken.None);

        Assert.False(await TestDatabase.Context.PendingRenames.AnyAsync());
        Assert.True(File.Exists(track.AudioFile.FilePath));
    }
}
