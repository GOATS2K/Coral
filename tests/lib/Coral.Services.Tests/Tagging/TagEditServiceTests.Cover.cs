using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Coral.Services.Tagging;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>Covers: into the files, the folder or only Coral, which cover the album shows after scans, and Undo.</summary>
public partial class TagEditServiceTests
{
    private Task<byte[]> Colour(string colour, string size = "8x8") => TagFixtures.Picture(_root, colour, size);

    private string Folder => Path.Combine(_root, "Neptune - Discovery");
    private string InFolder(string name) => Path.Combine(Folder, name);

    private Task<List<Track>> Tracks() => TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile)
        .Where(t => t.AudioFile.LibraryId == _library.Id).OrderBy(t => t.TrackNumber).ToListAsync();

    /// <summary>Five files in the album, in place of two.</summary>
    private static Task MoreFiles(string folder)
    {
        for (var i = 3; i <= 5; i++)
            File.Copy(Directory.GetFiles(folder, "01*.flac").Single(), Path.Combine(folder, $"0{i} - More.flac"));
        return Task.CompletedTask;
    }

    /// <summary>The one album of the library.</summary>
    private async Task<Guid> OneAlbum() => Assert.Single((await Tracks()).Select(t => t.AlbumId).Distinct());

    private async Task<string?> Shown(Guid albumId) =>
        (await TestDatabase.Context.Artworks.AsNoTracking().SingleOrDefaultAsync(a => a.AlbumId == albumId))?.GetPath(ArtworkSize.Original);

    private async Task Shows(byte[]? picture, Guid? albumId = null)
    {
        var shown = await Shown(albumId ?? await OneAlbum());
        if (picture == null)
            Assert.Null(shown);
        else
            Assert.True(shown != null && ArtworkImage.SamePicture(shown, picture), $"The album shows {shown ?? "no cover"}");
    }

    private Task<List<TagOverride>> CoverRowsNow() =>
        TestDatabase.Context.TagOverrides.AsNoTracking().Where(o => o.Key == TagKeys.Cover && o.Track.AudioFile.LibraryId == _library.Id).ToListAsync();

    private async Task<TagsSaveResultDto> SaveCover(TagEditService service, byte[]? picture, CoverTarget to, List<Guid>? only = null, string? joins = null,
        Guid? albumId = null) =>
        (await service.SaveCover(_user, albumId ?? await OneAlbum(), picture, to, only, joins, CancellationToken.None))!;

    private async Task Rescan()
    {
        await TestDatabase.Context.AudioFiles.Where(f => f.LibraryId == _library.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue));
        await Scan();
    }

    private async Task Undo(TagEditService service)
    {
        var undone = await service.Undo(_user, CancellationToken.None);
        Assert.All(undone!.Results, r => Assert.Equal(FileOutcome.Saved, r.Outcome));
    }

    private Task Rename(TagEditService service, IEnumerable<Track> tracks, string album) =>
        service.Save(_user, tracks.Select(t => Change(t.Id, ("album", album))).ToList(), SaveTarget.Files, CancellationToken.None);

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CoverInFiles_Shows_AlsoOverAFolderImage_AndAfterARescan_AndUndoGivesEverythingBack(bool folderImage)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(folderImage ? f => File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), yellow) : null);
        if (!folderImage)
            await SaveCover(service, yellow, CoverTarget.Files);
        var before = await Capture();
        var blue = await Colour("blue");

        var result = await SaveCover(service, blue, CoverTarget.Files);

        Assert.True(result.CanUndo);
        Assert.All(result.Results, r => Assert.Equal(FileOutcome.Saved, r.Outcome));
        Assert.All(await Tracks(), t => Assert.Contains(TagWriter.Read(t.AudioFile.FilePath)!.Pictures, p => p.Type == 3 && p.Data.AsSpan().SequenceEqual(blue)));
        await Shows(blue);
        await Rescan();
        await Shows(blue);
        // Only a folder image that would win needs Coral to remember the choice
        Assert.Equal(folderImage ? result.Saved : 0, (await CoverRowsNow()).Count);

        await Undo(service);

        Assert.True(before.SameAs(await Capture()));
        Assert.Empty(await CoverRowsNow());
        await Shows(yellow);
        await Rescan();
        await Shows(yellow);
    }

    private async Task<byte[]> YellowCover()
    {
        Directory.CreateDirectory(_root);
        return await Colour("yellow");
    }

    [SkippableTheory]
    [InlineData(CoverTarget.Files)]
    [InlineData(CoverTarget.Folder)]
    [InlineData(CoverTarget.Coral)]
    public async Task ARemovedCover_StaysRemoved_AndUndoBringsItBack(CoverTarget to)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(f => File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), yellow));
        var before = await Capture();

        await SaveCover(service, null, to);

        await Shows(null);
        await Rescan();
        await Shows(null);
        Assert.Equal(to != CoverTarget.Folder, File.Exists(InFolder("cover.jpg")));
        if (to == CoverTarget.Files)
            Assert.All(await Tracks(), t => Assert.Null(CoverPlace.In(TagWriter.Read(t.AudioFile.FilePath)!.Pictures)));

        await Undo(service);

        Assert.True(before.SameAs(await Capture()));
        await Shows(yellow);
    }

    /// <summary>Replaced (also an image of another type), and none before; Undo gives back the folder byte for byte.</summary>
    [SkippableTheory]
    [InlineData("cover.jpg")]
    [InlineData("Cover.PNG")]
    [InlineData(null)]
    public async Task CoverInFolder_TakesTheOldImagesPlace_AndUndoGivesItBack(string? old)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(async f =>
        {
            if (old != null)
                await File.WriteAllBytesAsync(Path.Combine(f, old), yellow);
            await File.WriteAllTextAsync(Path.Combine(f, "cover.pdf"), "a booklet");
            await File.WriteAllBytesAsync(Path.Combine(f, "back.jpg"), yellow);
        });
        var before = await Capture();
        var blue = await Colour("blue");
        Assert.True(await service.OffersFolder(await OneAlbum(), CancellationToken.None));

        var result = await SaveCover(service, blue, CoverTarget.Folder);

        Assert.True(result.CanUndo);
        Assert.Equal(blue, await File.ReadAllBytesAsync(InFolder(old == "Cover.PNG" ? old : "cover.png")));
        Assert.Equal(old == "cover.jpg" ? ["back.jpg", "cover.pdf", "cover.png"] : new[] { "back.jpg", "cover.pdf", old ?? "cover.png" },
            Directory.GetFiles(Folder).Select(f => Path.GetFileName(f)!).Where(f => !f.EndsWith(".flac")).Order(StringComparer.OrdinalIgnoreCase));
        await Shows(blue);
        await Rescan();
        await Shows(blue);

        await Undo(service);

        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>One old image can't be removed: it is named, the others go, the new cover shows, and Undo gives back all.</summary>
    [SkippableFact]
    public async Task CoverInFolder_AnOldImageThatCantGo_IsReported()
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        await Start(async f =>
        {
            foreach (var name in new[] { "cover.jpg", "cover.jpeg", "cover.webp" })
                await File.WriteAllBytesAsync(Path.Combine(f, name), yellow);
        });
        var before = await Capture();
        var blue = await Colour("blue");
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System));
        var refused = false;
        steps.At = (step, _) =>
        {
            if (step != "delete" || refused)
                return;
            refused = true;
            throw new UnauthorizedAccessException();
        };

        var result = await SaveCover(Service(steps), blue, CoverTarget.Folder);

        Assert.Equal(3, result.Saved);
        Assert.Equal(["cover.png", "cover.jpeg", "cover.jpg", "cover.webp"], result.Results.Select(r => r.FileName));
        Assert.Equal("cover.jpeg", Assert.Single(result.Results, r => r.Outcome == FileOutcome.NotSaved).FileName);
        Assert.Equal(2, Directory.GetFiles(Folder, "cover.*").Length);
        await Shows(blue);
        await Rescan();
        await Shows(blue);

        await Undo(Service());

        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>A read-only mount: removing the image says so and offers Coral, whose row then hides it. Undo brings it back.</summary>
    [SkippableFact]
    public async Task RemovedFromAReadOnlyFolder_SaysSo_AndCanBeSavedInCoral()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(System.OperatingSystem.IsWindows(), "EROFS is Linux's and macOS's code");
        var yellow = await YellowCover();
        var service = await Start(f => File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), yellow));
        var before = await Capture();
        const int readOnlyFileSystem = 30;
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System));
        steps.At = (step, _) => { if (step == "delete") { steps.At = null; throw new IOException("Read-only file system", readOnlyFileSystem); } };

        var result = await SaveCover(Service(steps), null, CoverTarget.Folder);

        var failed = Assert.Single(result.Results);
        Assert.Equal((TagEditService.ReadOnlyReason, true, "cover.jpg"), (failed.Reason, failed.CanSaveInCoral, failed.FileName));
        await Shows(yellow);
        await SaveCover(service, null, CoverTarget.Coral, [failed.TrackId], result.SaveId);
        await Shows(null);
        await Undo(service);
        Assert.True(before.SameAs(await Capture()));
        await Shows(yellow);
    }

    [SkippableFact]
    public async Task CoverInFolder_ChangedSince_IsLeftAsItIs()
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(f => File.WriteAllBytesAsync(Path.Combine(f, "cover.png"), yellow));
        await SaveCover(service, await Colour("blue"), CoverTarget.Folder);
        var theirs = await Colour("green", "16x16");
        await File.WriteAllBytesAsync(InFolder("cover.png"), theirs);

        var undone = await service.Undo(_user, CancellationToken.None);

        Assert.Equal(TagEditService.ChangedSinceSave, Assert.Single(undone!.Results).Reason);
        Assert.Equal(theirs, await File.ReadAllBytesAsync(InFolder("cover.png")));
    }

    [SkippableFact]
    public async Task Folder_IsNotOffered_WhenAnotherAlbumIsThere()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var tracks = await Tracks();
        await Rename(service, tracks.Take(1), "Another Album");

        Assert.False(await service.OffersFolder((await Tracks())[^1].AlbumId, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => SaveCover(service, null, CoverTarget.Folder, albumId: tracks[^1].AlbumId));
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CoverInCoral_StaysWhenAFileJoins_AndThenTheAlbumIsRenamed(bool removed)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(f => File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), yellow));
        var before = await Capture();
        var picture = removed ? null : await Colour("blue");

        await SaveCover(service, picture, CoverTarget.Coral);

        Assert.True(before.SameAs(await Capture()));
        await Shows(picture);

        var first = (await Tracks())[0].AudioFile.FilePath;
        File.Copy(first, InFolder("99 - Bonus.flac"));
        await Scan();
        await Shows(picture);
        Assert.Equal(before.Tracks.Count, (await CoverRowsNow()).Count);

        var old = await OneAlbum();
        await Rename(service, await Tracks(), "Discovery (Deluxe)");
        Assert.NotEqual(old, await OneAlbum());
        await Shows(picture);
        await Rescan();
        await Shows(picture);
    }

    /// <summary>
    /// A joined album (its tracks have different years): a scan puts a file on the album of its own tags first, which takes
    /// the folder's image. The chosen cover, or none, stays.
    /// </summary>
    [SkippableTheory]
    [InlineData(CoverTarget.Files, true)]
    [InlineData(CoverTarget.Folder, true)]
    [InlineData(CoverTarget.Coral, true)]
    [InlineData(CoverTarget.Files, false)]
    [InlineData(CoverTarget.Folder, false)]
    [InlineData(CoverTarget.Coral, false)]
    public async Task AJoinedAlbum_KeepsTheChosenCover(CoverTarget to, bool removed)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(async f =>
        {
            await MoreFiles(f);
            await File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), yellow);
        });
        await service.Save(_user, (await Tracks()).Select((t, i) => Change(t.Id, ("track", $"{i + 1}"))).ToList(), SaveTarget.Files, CancellationToken.None);
        // A scan of two files, as one of the whole folder makes it one album by its first file
        await service.Save(_user, (await Tracks()).Take(2).Select(t => Change(t.Id, ("date", "2019"))).ToList(), SaveTarget.Files, CancellationToken.None);
        var album = await OneAlbum();
        Assert.StartsWith(AlbumIdentity.JoinPrefix, (await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == album)).GroupKey);
        var before = await Capture();
        var picture = removed ? null : await Colour("blue");

        await SaveCover(service, picture, to);

        await Shows(picture);
        // One file, then all of them
        var one = (await Tracks())[0].AudioFileId;
        await TestDatabase.Context.AudioFiles.Where(f => f.Id == one).ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue));
        await Scan();
        await Shows(picture);
        await Rescan();
        await Shows(picture);

        await Undo(service);
        Assert.True(before.SameAs(await Capture()));
        await Shows(yellow);
    }

    /// <summary>One track that moves to another album never changes that album's cover, and finds its own again.</summary>
    [SkippableTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ATrackThatMovesToAnotherAlbum_DoesNotBringItsCover(bool removed, bool onlyTrack)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(MoreFiles);
        var tracks = await Tracks();
        var split = onlyTrack ? 1 : tracks.Count - 2;
        await Rename(service, tracks.Take(split), "First");
        await Rename(service, tracks.Skip(split), "Second");
        tracks = await Tracks();
        var (first, second) = (tracks[0].AlbumId, tracks[^1].AlbumId);
        var picture = removed ? null : await Colour("blue");
        await SaveCover(service, picture, CoverTarget.Coral, albumId: first);
        var secondCover = await Shown(second);
        Assert.NotNull(secondCover);

        await Rename(service, tracks.Take(1), "Second");

        Assert.Equal(second, (await TrackById(tracks[0].Id)).AlbumId);
        if (picture == null)
            Assert.NotNull(await Shown(second));
        else
            Assert.False(ArtworkImage.SamePicture((await Shown(second))!, picture));

        await Undo(service);

        await Shows(picture, (await TrackById(tracks[0].Id)).AlbumId);
    }

    /// <summary>Some files can't be written: the album keeps one cover, "Save in Coral" joins the save, one Undo takes back all.</summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ReadOnlyFiles_ThenSaveInCoral_IsOneSaveWithOneUndo(int readOnly)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(MoreFiles);
        await SaveCover(service, yellow, CoverTarget.Files);
        var before = await Capture();
        var tracks = await Tracks();
        var locked = tracks.Take(readOnly).ToList();
        locked.ForEach(t => File.SetAttributes(t.AudioFile.FilePath, FileAttributes.ReadOnly));
        var blue = await Colour("blue");

        var result = await SaveCover(service, blue, CoverTarget.Files);

        var failed = result.Results.Where(r => r.Outcome == FileOutcome.NotSaved).ToList();
        Assert.Equal(locked.Select(t => t.Id).Order(), failed.Select(r => r.TrackId).Order());
        Assert.All(failed, r => Assert.True(r.Reason == TagEditService.ReadOnlyReason && r.CanSaveInCoral));
        await Shows(blue);
        // The file with the old cover is scanned again
        await TestDatabase.Context.AudioFiles.Where(f => f.Id == locked[0].AudioFileId).ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue));
        await Scan();
        await Shows(blue);

        foreach (var file in failed)
        {
            var joined = await SaveCover(service, blue, CoverTarget.Coral, [file.TrackId], result.SaveId);
            Assert.Equal(result.SaveId, joined.SaveId);
        }
        Assert.Equal(tracks.Count, (await CoverRowsNow()).Count);

        await Undo(service);

        locked.ForEach(t => File.SetAttributes(t.AudioFile.FilePath, FileAttributes.Normal));
        Assert.True(before.SameAs(await Capture()));
        Assert.Empty(await CoverRowsNow());
        await Shows(yellow);
    }

    /// <summary>The same after a Folder save: the old image isn't lost by the click.</summary>
    [SkippableFact]
    public async Task ASaveThatJoins_KeepsTheOldFolderImage()
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(f => File.WriteAllBytesAsync(Path.Combine(f, "cover.png"), yellow));
        var before = await Capture();
        var blue = await Colour("blue");
        var result = await SaveCover(service, blue, CoverTarget.Folder);

        await SaveCover(service, blue, CoverTarget.Coral, [Guid.Empty], result.SaveId);
        await Undo(service);

        Assert.True(before.SameAs(await Capture()));
        Assert.Empty(await CoverRowsNow());
        await Shows(yellow);
    }

    /// <summary>Files without album tags are grouped by their pictures: they are never written, and Coral's cover splits nothing.</summary>
    [SkippableFact]
    public async Task AnAlbumWithoutAlbumTags_StaysOneAlbum()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        await service.Save(_user, (await Tracks()).Select(t => Change(t.Id, ("album", null))).ToList(), SaveTarget.Files, CancellationToken.None);
        var album = await OneAlbum();
        var before = await Capture();
        var blue = await Colour("blue");

        var result = await SaveCover(service, blue, CoverTarget.Files);

        Assert.All(result.Results, r => Assert.Equal(TagEditService.NoAlbumNameReason, r.Reason));
        Assert.Equal(0, result.Saved);
        Assert.True(before.SameAs(await Capture()));

        await SaveCover(service, blue, CoverTarget.Coral, result.Results.Take(1).Select(r => r.TrackId).ToList(), result.SaveId);
        await Rescan();

        Assert.Equal(album, await OneAlbum());
        await Shows(blue);
    }

    [SkippableTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task APlayingFile_ShowsTheCoverAtOnce_AndGetsItWhenItIsFree(bool folderImage, bool anotherAppChangedIt)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(folderImage ? f => File.WriteAllBytesAsync(Path.Combine(f, "cover.png"), yellow) : null);
        var track = (await Tracks())[0];
        _playing.Update([track.Id]);
        var blue = await Colour("blue");

        var result = await SaveCover(service, blue, CoverTarget.Files);

        Assert.Equal(FileOutcome.Waiting, result.Results.Single(r => r.TrackId == track.Id).Outcome);
        await Shows(blue);
        var theirs = await Colour("green");
        if (anotherAppChangedIt)
            Assert.True((await new TagWriter(NullLogger<TagWriter>.Instance).WriteAsync(track.AudioFile.FilePath,
                new TagChanges(new Dictionary<string, string?>(), new CoverChange(new FilePicture(3, "image/png", "", theirs))), null, CancellationToken.None)).Ok);

        _playing.Update([]);
        await service.WriteWaiting(null, CancellationToken.None);

        Assert.Equal(anotherAppChangedIt ? theirs : blue, CoverPlace.In(TagWriter.Read(track.AudioFile.FilePath)!.Pictures)!.Data);
        var rows = await CoverRowsNow();
        Assert.All(rows, r => Assert.False(r.WritePending));
        Assert.Equal(folderImage || anotherAppChangedIt, rows.Any(r => r.TrackId == track.Id));
        await Rescan();
        await Shows(blue);
    }

    /// <summary>A cover waits for playing files, then the user picks another one: the last choice stays, and Undo goes back to the first.</summary>
    [SkippableTheory]
    [InlineData(CoverTarget.Coral, false)]
    [InlineData(CoverTarget.Coral, true)]
    [InlineData(CoverTarget.Folder, false)]
    [InlineData(CoverTarget.Folder, true)]
    public async Task ALaterChoice_ReplacesACoverThatWaits(CoverTarget to, bool removed)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var before = await Capture();
        var tracks = await Tracks();
        _playing.Update([.. tracks.Select(t => t.Id)]);
        var blue = await Colour("blue");
        await SaveCover(service, blue, CoverTarget.Files);
        var last = removed ? null : await Colour("green");

        await SaveCover(service, last, to);
        _playing.Update([]);
        await service.WriteWaiting(null, CancellationToken.None);
        await Rescan();

        await Shows(last);
        Assert.DoesNotContain(await CoverRowsNow(), r => r.WritePending || r.Value!.Contains(CoverStore.Hash(blue)));
        var now = await Capture();
        Assert.All(before.Tracks, t => Assert.Equal(t.Value.Bytes, now.Tracks[t.Key].Bytes));

        await Undo(service);
        await Shows(blue);
        await service.WriteWaiting(null, CancellationToken.None);
        Assert.All(tracks, t => Assert.Equal(blue, CoverPlace.In(TagWriter.Read(t.AudioFile.FilePath)!.Pictures)!.Data));
        await Shows(blue);
    }

    /// <summary>A row kept by the first save (a folder image would win) must not look like another app's change to the next ones.</summary>
    [SkippableFact]
    public async Task APlayingFile_WhoseCoverWasSavedBefore_StillGetsTheNewOne()
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        var service = await Start(f => File.WriteAllBytesAsync(Path.Combine(f, "cover.jpg"), yellow));
        var track = (await Tracks())[0];
        await SaveCover(service, await Colour("blue"), CoverTarget.Files);
        Assert.Equal(CoverStore.Hash(await Colour("blue")), (await CoverRowsNow()).Single(r => r.TrackId == track.Id).FileValue);

        // Twice: after the second save the row was kept by the end of the wait
        foreach (var colour in new[] { "green", "gray" })
        {
            var picture = await Colour(colour);
            _playing.Update([track.Id]);
            await SaveCover(service, picture, CoverTarget.Files);
            _playing.Update([]);
            await service.WriteWaiting(null, CancellationToken.None);

            Assert.Equal(picture, CoverPlace.In(TagWriter.Read(track.AudioFile.FilePath)!.Pictures)!.Data);
            Assert.Equal(CoverStore.Hash(picture), (await CoverRowsNow()).Single(r => r.TrackId == track.Id).FileValue);
            await Shows(picture);
        }
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASaveCutOffAfterTheFolderImage_GoesBackAtTheNextStart(bool imageBefore)
    {
        Ffmpeg.SkipUnlessInstalled();
        var yellow = await YellowCover();
        await Start(imageBefore ? f => File.WriteAllBytesAsync(Path.Combine(f, "cover.png"), yellow) : null);
        var before = await Capture();
        var shown = await File.ReadAllBytesAsync((await Shown(await OneAlbum()))!);
        var album = await OneAlbum();
        var blue = await Colour("blue");
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System));
        var swapped = false;
        steps.At = (step, _) => { if (step == "swap" && swapped) throw new StepStopped(step); swapped = step == "swap"; };

        await Assert.ThrowsAsync<StepStopped>(() => SaveCover(Service(steps), blue, CoverTarget.Folder, albumId: album));
        Assert.Equal(blue, await File.ReadAllBytesAsync(InFolder("cover.png")));
        TestDatabase.Context.ChangeTracker.Clear();
        await Service().Recover(CancellationToken.None);

        Assert.True(before.SameAs(await Capture()));
        await Shows(shown);
    }

    [SkippableFact]
    public async Task TheCleanup_KeepsWhatARowOrAnUndoNeeds()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var (blue, green, gray) = (await Colour("blue"), await Colour("green"), await Colour("gray"));
        await SaveCover(service, blue, CoverTarget.Coral);
        await SaveCover(service, green, CoverTarget.Coral);
        var unused = CoverStore.PathOf(CoverStore.Add(gray));

        await service.Recover(CancellationToken.None);

        Assert.False(File.Exists(unused));
        Assert.All(new[] { blue, green }, p => Assert.True(File.Exists(CoverStore.PathOf(CoverStore.Hash(p) + ".png"))));
        await Undo(service);
        await Shows(blue);
        await service.Recover(CancellationToken.None);
        Assert.False(File.Exists(CoverStore.PathOf(CoverStore.Hash(green) + ".png")));
    }

    [SkippableFact]
    public async Task ACoverOnlyInCoral_OutlivesItsMusicFolder()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var blue = await Colour("blue");
        await SaveCover(service, blue, CoverTarget.Coral);
        await Shows(blue);

        async Task Remove()
        {
            await Indexer().RemoveLibrary(_library);
            _library = new MusicLibrary { Id = Guid.NewGuid(), LibraryPath = _root, AudioFiles = [] };
            // Every scan of the server has its own context
            TestDatabase.Context = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite(TestDatabase.Context.Database.GetDbConnection()).Options);
            TestDatabase.Context.MusicLibraries.Add(_library);
            await TestDatabase.Context.SaveChangesAsync();
            service = Service();
        }

        await Remove();
        // Its rows have no track to go back to now. Then the test's refresh scans the folder, and all is back
        await Undo(service);
        await Shows(blue);
        await Remove();
        // Only the remembered row names the picture
        _undo.Clear(_user);
        await service.Recover(CancellationToken.None);
        Assert.True(File.Exists(CoverStore.PathOf(CoverStore.Hash(blue) + ".png")));
        await Scan();
        await Shows(blue);
    }

    /// <summary>400×400, red down to the row, then black.</summary>
    private static byte[] Red(int rows)
    {
        using var bitmap = new SKBitmap(400, 400);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        using var paint = new SKPaint { Color = SKColors.Red };
        canvas.DrawRect(0, 0, 400, rows, paint);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [SkippableFact]
    public async Task TheCheckForCutCovers_LeavesACoverChosenInCoral()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        await SaveCover(service, Red(400), CoverTarget.Files);
        // The files' picture, black below its top: a cut cover looks like this
        var picture = Red(150);
        await SaveCover(service, picture, CoverTarget.Coral);
        var shown = await Shown(await OneAlbum());

        await new CoverRepair(TestDatabase.Context, new ArtworkService(TestDatabase.Context, NullLogger<ArtworkService>.Instance),
            NullLogger.Instance).CheckAll(CancellationToken.None);

        Assert.Equal(shown, await Shown(await OneAlbum()));
    }

    [SkippableFact]
    public async Task WhatIsNoPicture_ChangesNothing()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start();
        var before = await Capture();
        var shown = await Shown(await OneAlbum());
        var whole = await Colour("blue", "900x900");

        foreach (var (bytes, reason) in new[]
                 {
                     ("text"u8.ToArray(), CoverStore.NotAPicture), (whole[..(whole.Length / 2)], CoverStore.NotAPicture),
                     (new byte[CoverStore.MaxBytes + 1], CoverStore.TooLarge),
                 })
        {
            var e = await Assert.ThrowsAsync<ArgumentException>(() => SaveCover(service, bytes, CoverTarget.Files));
            Assert.Equal(reason, e.Message);
        }

        Assert.True(before.SameAs(await Capture()));
        Assert.Equal(shown, await Shown(await OneAlbum()));
        Assert.Null(await service.Undo(_user, CancellationToken.None));
    }
}
