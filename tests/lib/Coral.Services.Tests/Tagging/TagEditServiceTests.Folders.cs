using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Tagging;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>Tag to filename with folders: real files move inside a music folder, and the library follows.</summary>
public partial class TagEditServiceTests
{
    private sealed record Go(Guid Id, string Name, string? Folder);

    private static List<TrackNameDto> Names(IEnumerable<Go> files) => files.Select(f => new TrackNameDto(f.Id, f.Name, f.Folder)).ToList();

    private Task<TagsSaveResultDto> Move(TagEditService service, params Go[] files) => service.Rename(_user, Names(files), CancellationToken.None);

    private static Task<NamesCheckDto> CheckMove(TagEditService service, params Go[] files) => service.CheckNames(Names(files), CancellationToken.None);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    /// <summary>All of the album's files to one folder, under their own names.</summary>
    private async Task<Go[]> AllTo(string folder) => (await Tracks()).Select(t => new Go(t.Id, NameOf(t), folder)).ToArray();

    private async Task<Guid> Favourite()
    {
        var album = await OneAlbum();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { Id = Guid.NewGuid(), UserId = _user, AlbumId = album });
        await TestDatabase.Context.SaveChangesAsync();
        return album;
    }

    private Task<bool> IsFavourite(Guid album) =>
        TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters().AnyAsync(f => f.UserId == _user && f.AlbumId == album);

    private static async Task Retag(string folder, Action<ATL.Track, int> change)
    {
        foreach (var (file, i) in Directory.GetFiles(folder, "*.flac").Order(StringComparer.Ordinal).Select((f, i) => (f, i)))
        {
            var tags = new ATL.Track(file);
            change(tags, i);
            Assert.True(await tags.SaveAsync());
        }
    }

    /// <summary>The journal outside the music folder, for the tests that take its drive away.</summary>
    private void JournalElsewhere() => _undo = new TagUndoStore(Path.Combine(_root + "-journal"));

    private TagSteps StopAt(string step, int time) => new(_undo, new OwnChanges(TimeProvider.System))
    {
        At = Stopper(step, time),
    };

    /// <summary>Stops at a step's nth start. Each step is told twice: before and after it.</summary>
    private static Action<string, int> Stopper(string step, int time)
    {
        var seen = 0;
        return (now, _) => { if (now == step && ++seen == time * 2 - 1) throw new StepStopped(step); };
    }

    // MARK: Moving

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAlbumMovesWithItsCover_KeepsEverything_AndUndoBringsItBack(bool albumArtist)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (service, ids) = await AlbumWithPlaylist();
        if (!albumArtist)
        {
            await Retag(Folder, (t, _) => t.AlbumArtist = "");
            await Rescan();
        }
        var album = await Favourite();
        // The old folder in a folder of its own: both are empty after the move
        Assert.Equal(albumArtist, !(await AlbumKey(album)).StartsWith("dir:"));
        var before = await Capture();
        var move = await AllTo("Neptune/2022 - Discovery");

        var check = await CheckMove(service, move);
        var result = await Move(service, move);
        await Rescan();

        Assert.Equal((1, 0, 0), (check.OldFolders, check.Problems.Count, check.Folders.Count));
        Assert.Equal(ids.Count, result.Saved);
        Assert.DoesNotContain(result.Results, r => r.TrackId == Guid.Empty);
        Assert.False(Directory.Exists(Folder));
        Assert.True(File.Exists(At("Neptune", "2022 - Discovery", "cover.jpg")));
        var after = await Capture();
        Assert.Equal((before.PlaylistRows, before.Plays), (after.PlaylistRows, after.Plays));
        foreach (var f in move)
        {
            Assert.Equal(At("Neptune", "2022 - Discovery", f.Name), after.Tracks[f.Id].Path);
            Assert.Equal(before.Tracks[f.Id].Bytes, after.Tracks[f.Id].Bytes);
        }
        Assert.Equal(album, await OneAlbum());
        Assert.True(await IsFavourite(album));

        var undone = (await service.Undo(_user, CancellationToken.None))!;
        await Rescan();

        Assert.Equal(ids.Count, undone.Saved);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
        Assert.False(Directory.Exists(At("Neptune")));
        Assert.Equal(album, await OneAlbum());
        Assert.True(await IsFavourite(album));
    }

    private async Task<string> AlbumKey(Guid album) =>
        (await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == album)).GroupKey ?? "";

    /// <summary>From Artist/Album to the folder above it: both ways one folder is inside the other.</summary>
    [SkippableFact]
    public async Task AnAlbumWithoutAnArtistThatMovesOneFolderDown_KeepsItsId()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(folder => Retag(folder, (t, _) => t.AlbumArtist = ""));
        var album = await Favourite();

        await Move(service, await AllTo("Neptune - Discovery/Inside"));
        await Rescan();
        Assert.Equal(album, await OneAlbum());
        await Undo(service);
        await Rescan();

        Assert.Equal(album, await OneAlbum());
        Assert.True(await IsFavourite(album));
        Assert.False(Directory.Exists(At("Neptune - Discovery", "Inside")));
    }

    /// <summary>To the folder above: the tracks that stay keep the album, until the last one leaves. What is remembered of it does too.</summary>
    [SkippableFact]
    public async Task PartOfAnAlbumWithoutAnArtistThatMovesOneFolderUp_LeavesTheAlbumWithTheRest()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            await Retag(folder, (t, _) => t.AlbumArtist = "");
            File.Copy(Directory.GetFiles(folder, "02*.flac").First(), Path.Combine(folder, "03 - Third.flac"));
            Directory.CreateDirectory(At("Neptune"));
            Directory.Move(folder, At("Neptune", "Discovery"));
        });
        var album = await Favourite();
        var before = await Capture();
        var key = await AlbumKey(album);
        var tracks = await Tracks();
        foreach (var t in tracks)
            TestDatabase.Context.RememberedTracks.Add(new RememberedTrack
            {
                Id = t.Id, FilePath = t.AudioFile.FilePath, FileSizeInBytes = t.AudioFile.FileSizeInBytes, Title = t.Title, Artist = "", Analysis = "{}", Plays = "[]", HiddenBy = "[]",
            });
        TestDatabase.Context.RememberedAlbums.Add(new RememberedAlbum { Id = Guid.NewGuid(), Name = "Discovery", GroupKey = key, TrackIds = tracks.Select(t => t.Id).ToList(), FavoritedBy = "[]" });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        async Task<string?> Remembered() => (await TestDatabase.Context.RememberedAlbums.AsNoTracking().SingleAsync()).GroupKey;

        // Without the scan, which gives remembered tracks back
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System));
        var noScan = new TagEditService(TestDatabase.Context, new TagWriter(Microsoft.Extensions.Logging.Abstractions.NullLogger<TagWriter>.Instance), _queue, _playing,
            NSubstitute.Substitute.For<ILibraryRefresh>(), _undo, steps, NSubstitute.Substitute.For<Coral.Services.IArtworkService>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TagEditService>.Instance);
        await Move(noScan, new Go(tracks[0].Id, NameOf(tracks[0]), "Neptune"));
        Assert.Equal((key, key), (await AlbumKey(album), await Remembered()));
        await noScan.Undo(_user, CancellationToken.None);
        await Move(noScan, tracks.Select(t => new Go(t.Id, NameOf(t), "Neptune")).ToArray());
        Assert.Equal((At("Neptune").ToLowerInvariant(), At("Neptune").ToLowerInvariant()), ((await AlbumKey(album))["dir:".Length..], (await Remembered())!["dir:".Length..]));
        await noScan.Undo(_user, CancellationToken.None);
        Assert.Equal((key, key), (await AlbumKey(album), await Remembered()));
        await TestDatabase.Context.RememberedTracks.ExecuteDeleteAsync();
        await TestDatabase.Context.RememberedAlbums.ExecuteDeleteAsync();

        await Move(service, new Go(tracks[0].Id, NameOf(tracks[0]), "Neptune"));
        await Rescan();

        Assert.All((await Tracks()).Where(t => t.Id != tracks[0].Id), t => Assert.Equal(album, t.AlbumId));
        Assert.NotEqual(album, (await TrackById(tracks[0].Id)).AlbumId);
        Assert.True(await IsFavourite(album));
        await Undo(service);
        await Rescan();
        Assert.Equal(album, await OneAlbum());
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>Two discs with different years are two albums by their tags, and one by their folder (AlbumJoins).</summary>
    [SkippableFact]
    public async Task AJoinedAlbumWithoutAnArtist_KeepsItsId()
    {
        Ffmpeg.SkipUnlessInstalled();
        var writer = new TagWriter(Microsoft.Extensions.Logging.Abstractions.NullLogger<TagWriter>.Instance);
        var service = await Start(async folder =>
        {
            foreach (var (from, i) in Directory.GetFiles(folder, "*.flac").Select((f, i) => (f, i)))
            {
                var file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, $"CD{i + 1}")).FullName, Path.GetFileName(from));
                File.Move(from, file);
                Assert.True((await writer.WriteAsync(file, new TagChanges(new Dictionary<string, string?> { ["album_artist"] = null, ["date"] = $"{2020 + i}" }),
                    null, CancellationToken.None)).Ok);
            }
        });
        var album = await Favourite();
        Assert.StartsWith("join:dir:", await AlbumKey(album));
        var oldKeys = await TestDatabase.Context.AlbumRedirects.AsNoTracking().Where(r => r.ToAlbumId == album).Select(r => r.GroupKey).ToListAsync();

        await Move(service, (await Tracks()).Select(t => new Go(t.Id, NameOf(t), $"Neptune/Discovery/{Path.GetFileName(Path.GetDirectoryName(t.AudioFile.FilePath))}")).ToArray());
        await Rescan();

        Assert.Equal(album, await OneAlbum());
        Assert.NotEmpty(oldKeys);
        Assert.Contains("neptune" + Path.DirectorySeparatorChar + "discovery", await AlbumKey(album));
        Assert.All(await TestDatabase.Context.AlbumRedirects.AsNoTracking().Where(r => r.ToAlbumId == album).ToListAsync(), r => Assert.DoesNotContain(r.GroupKey, oldKeys));
        await Undo(service);
        await Rescan();
        Assert.Equal(album, await OneAlbum());
        Assert.True(await IsFavourite(album));
    }

    [SkippableFact]
    public async Task AFolderThatHasTheSameAlbum_TakesTheTracksIn_AndUndoGivesTheOldAlbumBack()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            await Retag(folder, (t, _) => t.AlbumArtist = "");
            Directory.CreateDirectory(At("Same"));
            File.Copy(Directory.GetFiles(folder, "*.flac").Order(StringComparer.Ordinal).First(), At("Same", "copy.flac"));
        });
        var moving = (await Tracks()).Where(t => t.AudioFile.FilePath.StartsWith(Folder)).ToList();
        var album = Assert.Single(moving.Select(t => t.AlbumId).Distinct());
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { Id = Guid.NewGuid(), UserId = _user, AlbumId = album });
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { Id = Guid.NewGuid(), UserId = _user, TrackId = moving[0].Id, PlayedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        Assert.NotEqual(album, (await Tracks()).Single(t => t.AudioFile.FilePath == At("Same", "copy.flac")).AlbumId);
        var before = await Capture();

        await Move(service, moving.Select(t => new Go(t.Id, NameOf(t), "Same")).ToArray());
        await Rescan();

        var target = await OneAlbum();
        Assert.True(await IsFavourite(target));
        Assert.Equal(target, await Coral.Services.Indexer.AlbumRedirects.Resolve(TestDatabase.Context, album));
        await Undo(service);
        await Rescan();
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
        Assert.All(await Tracks(), t => Assert.Equal(t.AudioFile.FilePath.StartsWith(Folder), t.AlbumId == album));
        Assert.True(await IsFavourite(album));
    }

    // MARK: The cover and other files

    /// <summary>CD1 and CD2 count as their album's folder, as for the scan.</summary>
    [SkippableFact]
    public async Task DiscFolders_ShareTheCoverOfTheirAlbumFolder()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            await Retag(folder, (t, i) => t.DiscNumber = i % 2 + 1);
            await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), await TagFixtures.Picture(_root, "yellow"));
        });
        var before = await Capture();
        var discs = (await Tracks()).ToDictionary(t => t.Id, t => t.DiscNumber);
        var move = (await Tracks()).Select(t => new Go(t.Id, NameOf(t), $"Neptune/Discovery/CD{t.DiscNumber}")).ToArray();

        Assert.Equal(1, (await CheckMove(service, move)).OldFolders);
        await Move(service, move);
        await Rescan();

        Assert.True(File.Exists(At("Neptune", "Discovery", "cover.jpg")));
        Assert.False(Directory.Exists(Folder));
        Assert.Equal(discs, (await Tracks()).ToDictionary(t => t.Id, t => t.DiscNumber));
        await OneAlbum();
        await Undo(service);
        await Rescan();
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
        Assert.Equal(discs, (await Tracks()).ToDictionary(t => t.Id, t => t.DiscNumber));
    }

    /// <summary>The cover is in the folder above two folders of the album (Part 01, Part 02), or in a disc folder.</summary>
    [SkippableTheory]
    [InlineData("Part 01", "Part 02", "")]
    [InlineData("CD1", "CD2", "CD1")]
    public async Task TwoFoldersIntoOne_BringTheirCover(string one, string two, string coverIn)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            Directory.CreateDirectory(Path.Combine(folder, one));
            Directory.CreateDirectory(Path.Combine(folder, two));
            foreach (var (file, i) in Directory.GetFiles(folder, "*.flac").Select((f, i) => (f, i)))
                File.Move(file, Path.Combine(folder, i % 2 == 0 ? one : two, Path.GetFileName(file)));
            await File.WriteAllBytesAsync(Path.Combine(folder, coverIn, "Front.jpg"), await TagFixtures.Picture(_root, "yellow"));
        });
        var before = await Capture();

        await Move(service, await AllTo("Flat"));

        Assert.True(File.Exists(At("Flat", "Front.jpg")));
        Assert.False(Directory.Exists(Folder));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>One disc's folder is away, or its file was deleted since the last scan: only that file stays, with its reason.</summary>
    [SkippableTheory]
    [InlineData(true, TagEditService.DriveGoneReason)]
    [InlineData(false, TagEditService.ChangedReason)]
    public async Task AFileThatIsNotThere_KeepsNoOtherFileFromMoving(bool folderToo, string reason)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            foreach (var (file, i) in Directory.GetFiles(folder, "*.flac").Order(StringComparer.Ordinal).Select((f, i) => (f, i + 1)))
                File.Move(file, Path.Combine(Directory.CreateDirectory(Path.Combine(folder, $"CD{i}")).FullName, Path.GetFileName(file)));
            await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), await TagFixtures.Picture(_root, "yellow"));
        });
        var move = await AllTo("New");
        var gone = (await Tracks()).Single(t => t.AudioFile.FilePath.Contains("CD2"));
        File.Delete(gone.AudioFile.FilePath);
        if (folderToo)
            Directory.Delete(InFolder("CD2"));

        var check = await CheckMove(service, move);
        var result = await Move(service, move);

        Assert.Equal((0, 0), (check.Problems.Count, check.OldFolders));
        Assert.Equal(1, result.Saved);
        Assert.Equal(reason, Assert.Single(result.Results, r => r.TrackId == gone.Id).Reason);
        Assert.Single(Directory.GetFiles(At("New"), "*.flac"));
        Assert.True(File.Exists(InFolder("cover.jpg")));
        Assert.All((await service.Undo(_user, CancellationToken.None))!.Results, r => Assert.Equal(FileOutcome.Saved, r.Outcome));
        Assert.Single(Directory.GetFiles(InFolder("CD1"), "*.flac"));
    }

    [SkippableFact]
    public async Task AMoveIntoAFolderBelow_BringsTheCover()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (service, _) = await AlbumWithPlaylist();
        var before = await Capture();
        var move = await AllTo("Neptune - Discovery/2022 - Discovery");

        Assert.Equal(1, (await CheckMove(service, move)).OldFolders);
        await Move(service, move);

        Assert.True(File.Exists(InFolder(Path.Combine("2022 - Discovery", "cover.jpg"))));
        Assert.Empty(OnDisk());
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>An artist's picture over the artist's only album: the album's own image moves, the picture stays.</summary>
    [SkippableTheory]
    [InlineData("Another/Tide")]
    [InlineData("Moon Band/2020 - Tide")]
    public async Task TheAlbumsOwnImageMoves_NotTheOneOfTheFolderAbove(string to)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            Directory.CreateDirectory(At("Moon Band"));
            await File.WriteAllBytesAsync(Path.Combine(folder, "cover.jpg"), await TagFixtures.Picture(_root, "yellow"));
            await File.WriteAllBytesAsync(At("Moon Band", "folder.jpg"), await TagFixtures.Picture(_root, "blue"));
            Directory.Move(folder, At("Moon Band", "Tide"));
        });
        var before = await Capture();
        var move = await AllTo(to);

        Assert.Equal(1, (await CheckMove(service, move)).OldFolders);
        await Move(service, move);

        Assert.True(File.Exists(Path.Combine(At(to.Split('/')), "cover.jpg")));
        Assert.False(File.Exists(Path.Combine(At(to.Split('/')), "folder.jpg")));
        Assert.True(File.Exists(At("Moon Band", "folder.jpg")));
        Assert.False(Directory.Exists(At("Moon Band", "Tide")));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>Two discs with a cover each: the first one goes next to the music, where Coral looks for it.</summary>
    [SkippableTheory]
    [InlineData("CD1", "CD2")]
    [InlineData("Part 01", "Part 02")]
    public async Task TwoDiscsWithACoverEach_TheFirstGoesNextToTheMusic(string one, string two)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async folder =>
        {
            Discs(folder, one, two);
            await File.WriteAllBytesAsync(Path.Combine(folder, one, "cover.jpg"), await TagFixtures.Picture(_root, "yellow"));
            await File.WriteAllBytesAsync(Path.Combine(folder, two, "cover.jpg"), await TagFixtures.Picture(_root, "blue"));
        });
        var before = await Capture();
        var yellow = await File.ReadAllBytesAsync(InFolder(Path.Combine(one, "cover.jpg")));
        var move = await AllTo("Flat");

        Assert.Equal(1, (await CheckMove(service, move)).OldFolders);
        var result = await Move(service, move);

        Assert.All(result.Results, r => Assert.Equal(FileOutcome.Saved, r.Outcome));
        Assert.Equal(yellow, await File.ReadAllBytesAsync(At("Flat", "cover.jpg")));
        Assert.Equal([$"{two}/cover.jpg", "cover.jpg"], Others("Flat"));
        Assert.False(Directory.Exists(Folder));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>The album's two files in a folder each.</summary>
    private static void Discs(string folder, string one, string two)
    {
        foreach (var (file, i) in Directory.GetFiles(folder, "*.flac").Order(StringComparer.Ordinal).Select((f, i) => (f, i)))
            File.Move(file, Path.Combine(Directory.CreateDirectory(Path.Combine(folder, i % 2 == 0 ? one : two)).FullName, Path.GetFileName(file)));
    }

    /// <summary>Every file in a folder that isn't music, by its path in the folder.</summary>
    private string[] Others(string folder) => Directory.GetFiles(At(folder), "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
        .Where(f => !f.EndsWith(".flac")).Select(f => Path.GetRelativePath(At(folder), f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    private static void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"This is {path}");
    }

    /// <summary>What an album's folder has next to its music, with an empty folder and a system's file.</summary>
    private Task<TagEditService> WithOthers() => Start(folder =>
    {
        foreach (var name in new[] { "Discovery.cue", "rip.log", ".DS_Store", "Scans/back/01.png", "cover.jpg" })
            Write(Path.Combine(folder, name));
        Directory.CreateDirectory(Path.Combine(folder, "Empty"));
        return Task.CompletedTask;
    });

    /// <summary>Also below the old folder, and in a folder that has an image and music of its own.</summary>
    [SkippableTheory]
    [InlineData("Neptune/Discovery", false)]
    [InlineData("Neptune - Discovery/2022 - Discovery", false)]
    [InlineData("New", true)]
    public async Task EverythingElseInTheFolderGoesAlong_WithTheSameBytes(string to, bool taken)
    {
        var service = await WithOthers();
        if (taken)
        {
            Write(At("New", "folder.jpg"));
            Write(At("New", "other.flac"));
        }
        var before = await Capture();
        var move = await AllTo(to);

        Assert.Equal(1, (await CheckMove(service, move)).OldFolders);
        var result = await Move(service, move);

        Assert.Equal(move.Length, result.Results.Count);
        Assert.Equal(move.Length, result.Saved);
        Assert.Equal(new[] { ".DS_Store", "Discovery.cue", "Scans/back/01.png", "cover.jpg", "rip.log" }.Concat(taken ? ["folder.jpg"] : []).Order(StringComparer.Ordinal), Others(to));
        Assert.Equal($"This is {InFolder("Discovery.cue")}", await File.ReadAllTextAsync(At([.. to.Split('/'), "Discovery.cue"])));
        if (to.StartsWith("Neptune - Discovery"))
            Assert.Equal(At(to.Split('/')), Assert.Single(Directory.GetFileSystemEntries(Folder)));
        else
            Assert.False(Directory.Exists(Folder));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
        Assert.Equal(taken, Directory.Exists(At("New")));
    }

    /// <summary>Half of the music moves, or there is music that Coral doesn't know.</summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhileMusicStays_TheRestStays(bool half)
    {
        var service = await WithOthers();
        if (!half)
            Write(InFolder(Path.Combine("Bonus", "new.flac")));
        var move = (await AllTo("New")).Skip(half ? 1 : 0).ToArray();
        var before = await Capture();
        var others = Others("Neptune - Discovery");

        Assert.Equal(0, (await CheckMove(service, move)).OldFolders);
        Assert.Equal(move.Length, (await Move(service, move)).Saved);

        Assert.Equal(others, Others("Neptune - Discovery"));
        Assert.Empty(Others("New"));
        Assert.True(Directory.Exists(InFolder("Empty")));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>A taken name stays and is named. A system's own file stays without a word, also after Undo.</summary>
    [SkippableFact]
    public async Task ATakenNameOfAnotherFile_StaysAndIsNamed_ASystemsFileIsNot()
    {
        var service = await WithOthers();
        Write(At("New", ".DS_Store"));
        var before = await Capture();
        var move = await AllTo("New");
        Assert.Equal(1, (await CheckMove(service, move)).OldFolders);
        Write(At("New", "RIP.log"));
        Assert.Equal(0, (await CheckMove(service, move)).OldFolders);

        var result = await Move(service, move);

        var kept = Assert.Single(result.Results, r => r.Outcome == FileOutcome.NotSaved);
        Assert.Equal(("rip.log", "Another file is named rip.log."), (kept.FileName, kept.Reason));
        Assert.Equal([".DS_Store", "rip.log"], Others("Neptune - Discovery"));
        Assert.Equal($"This is {At("New", ".DS_Store")}", await File.ReadAllTextAsync(At("New", ".DS_Store")));
        File.Delete(At("New", "RIP.log"));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>The system made its file again in the old folder: Undo leaves both, and is done.</summary>
    [SkippableFact]
    public async Task UndoWithASystemsFileInTheWay_SaysNothing()
    {
        var service = await WithOthers();
        await Move(service, await AllTo("New"));
        Write(InFolder(".DS_Store"));

        Assert.All((await service.Undo(_user, CancellationToken.None))!.Results, r => Assert.Equal(FileOutcome.Saved, r.Outcome));

        Assert.Equal([".DS_Store"], Others("New"));
        Assert.Null(await service.Undo(_user, CancellationToken.None));
    }

    /// <summary>A disc's files follow it to a disc folder of its own, else they keep their folder.</summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FilesOfTwoDiscs_NeverMeet(bool flat)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(folder =>
        {
            Discs(folder, "CD1", "CD2");
            foreach (var name in new[] { "CD1/rip.log", "CD2/rip.log", "notes.txt" })
                Write(Path.Combine(folder, name));
            return Task.CompletedTask;
        });
        var before = await Capture();
        var move = (await Tracks()).Select(t => new Go(t.Id, NameOf(t), flat ? "New" : t.AudioFile.FilePath.Contains("CD1") ? "New/Disc 1" : "New/Disc 2")).ToArray();

        await Move(service, move);

        Assert.Equal(flat ? ["CD1/rip.log", "CD2/rip.log", "notes.txt"] : ["Disc 1/rip.log", "Disc 2/rip.log", "notes.txt"], Others("New"));
        Assert.False(Directory.Exists(Folder));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>One track goes to the other disc of its album: the disc's files stay with the music that stays, or that was there.</summary>
    [SkippableTheory]
    [InlineData("stays")]
    [InlineData("was there")]
    [InlineData("fails")]
    public async Task ATrackThatGoesToAnotherDisc_LeavesTheDiscsFiles(string music)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(folder =>
        {
            Discs(folder, "CD1", music == "was there" ? "CD2" : "CD1");
            foreach (var name in new[] { "CD1/rip.log", "CD1/Discovery.cue", "CD1/Scans/01.png", "CD1/cover.jpg" })
                Write(Path.Combine(folder, name));
            // With all music of CD1 gone its cover would go to the album's folder, which has none
            if (music == "was there")
                Write(Path.Combine(folder, "cover.jpg"));
            return Task.CompletedTask;
        });
        var before = await Capture();
        var others = Others("Neptune - Discovery");
        var tracks = (await Tracks()).Where(t => t.AudioFile.FilePath.Contains("CD1")).ToList();
        var move = tracks.Take(music == "fails" ? 2 : 1).Select(t => new Go(t.Id, NameOf(t), "Neptune - Discovery/CD2")).ToArray();

        Assert.Equal(0, (await CheckMove(service, move)).OldFolders);
        if (music == "fails")
        {
            // The second track is deleted between the plan and its own rename
            var renames = 0;
            service = Service(new TagSteps(_undo, new OwnChanges(TimeProvider.System))
            {
                At = (step, _) => { if (step == "rename" && ++renames == 2) File.Move(tracks[1].AudioFile.FilePath, At("away")); },
            });
        }
        var result = await Move(service, move);

        Assert.Equal(1, result.Saved);
        Assert.Equal(others, Others("Neptune - Discovery"));
        if (music == "fails")
            File.Move(At("away"), tracks[1].AudioFile.FilePath);
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>
    /// The folder above the album's: an artist's picture and notes stay in it. The album is "Discovery".
    /// </summary>
    [SkippableTheory]
    [InlineData("Moon Band", new[] { "Tide" })]
    [InlineData("Discovery - Discography", new[] { "Discovery" })]
    [InlineData("Discovery - Discography", new[] { "Discovery (CD 1)", "Discovery (CD 2)" })]
    [InlineData("Moon Band", new[] { "Part 01", "Part 02" })]
    [InlineData("Discovery", new[] { "Part 01" })]
    public async Task FilesInTheFolderAboveStay(string above, string[] albums)
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(folder =>
        {
            Discs(folder, albums[0], albums[^1]);
            Directory.Move(folder, At(above));
            foreach (var name in new[] { "artist.jpg", "notes.txt", $"{albums[0]}/rip.log" })
                Write(At(above, name));
            return Task.CompletedTask;
        });
        var before = await Capture();
        var move = await AllTo("New");

        Assert.Equal(1, (await CheckMove(service, move)).OldFolders);
        await Move(service, move);

        Assert.Equal(["artist.jpg", "notes.txt"], Directory.GetFileSystemEntries(At(above)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["rip.log"], Others("New"));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>Loose music directly in the music folder: only a tune's own Ableton file goes with it.</summary>
    [SkippableFact]
    public async Task AMusicFolderItself_KeepsItsOtherFiles()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(folder =>
        {
            foreach (var file in Directory.GetFiles(folder))
                File.Move(file, At(Path.GetFileName(file)));
            Directory.Delete(folder);
            Write(At("a.log"));
            Write(At("Other", "b.txt"));
            return Task.CompletedTask;
        });
        var track = (await Tracks())[0];
        Write(track.AudioFile.FilePath + ".asd");
        var before = await Capture();
        var move = await AllTo("New");

        Assert.Equal(0, (await CheckMove(service, move)).OldFolders);
        await Move(service, move);

        Assert.Equal([NameOf(track) + ".asd"], Others("New"));
        Assert.True(File.Exists(At("a.log")) && File.Exists(At("Other", "b.txt")));
        await Undo(service);
        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    [SkippableFact]
    public async Task ALinkedFolder_StaysWithWhatIsBehindIt()
    {
        Skip.If(System.OperatingSystem.IsWindows(), "Links need rights on Windows");
        var outside = Directory.CreateTempSubdirectory("coral-outside").FullName;
        try
        {
            Write(Path.Combine(outside, "mine.txt"));
            var service = await WithOthers();
            Directory.CreateSymbolicLink(InFolder("Link"), outside);
            var move = await AllTo("New");

            Assert.Equal(0, (await CheckMove(service, move)).OldFolders);
            await Move(service, move);

            Assert.True(File.Exists(Path.Combine(outside, "mine.txt")));
            Assert.Equal(InFolder("Link"), Assert.Single(Directory.GetFileSystemEntries(Folder)));
            Assert.True(File.Exists(At("New", "rip.log")));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    // MARK: Names and folders that can't be used

    [SkippableFact]
    public async Task ATakenNameInTheNewFolder_KeepsBothFiles()
    {
        var service = await StartWith();
        var (one, two) = (await Track("Gallileo"), await Track("Urbain"));
        Directory.CreateDirectory(At("New"));
        await File.WriteAllTextAsync(At("New", "Tide.flac"), "someone's");
        await File.WriteAllTextAsync(At("notes"), "a file");
        var before = await Capture();
        Go[] move = [new(one.Id, "tide.flac", "New"), new(two.Id, "two.flac", "Notes/In")];

        Assert.Equal([NameProblem.Taken, NameProblem.Taken], (await CheckMove(service, move)).Problems.Values);
        Assert.Equal(0, (await Move(service, move)).Saved);

        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    [SkippableFact]
    public async Task AFolderInOtherCase_IsUsedAsTheDiskSpellsIt()
    {
        var service = await StartWith();
        Directory.CreateDirectory(At("Moon Band", "Old"));
        var (one, two) = (await Track("Gallileo"), await Track("Urbain"));
        Go[] move = [new(one.Id, "1.flac", "moon band/New"), new(two.Id, "2.flac", "MOON BAND/new")];

        var check = await CheckMove(service, move);
        Assert.Equal(2, (await Move(service, move)).Saved);
        await Rescan();

        Assert.Equal(new() { ["moon band/New"] = "Moon Band/New", ["MOON BAND/new"] = "Moon Band/New" }, check.Folders);
        Assert.Equal(At("Moon Band", "New", "1.flac"), (await TrackById(one.Id)).AudioFile.FilePath);
        Assert.Equal(At("Moon Band", "New", "2.flac"), (await TrackById(two.Id)).AudioFile.FilePath);
        Assert.False(Directory.Exists(At("moon band")) && !Directory.EnumerateDirectories(_root).Contains(At("Moon Band")));
    }

    [SkippableTheory]
    [InlineData("..")]
    [InlineData("a/../../b")]
    [InlineData("/tmp")]
    [InlineData("a//b")]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("a\\b")]
    [InlineData("a:b")]
    [InlineData("a./b")]
    public async Task AFolderThatIsNoFolderInTheMusicFolder_IsRefused(string folder)
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        var before = await Capture();

        await Assert.ThrowsAsync<ArgumentException>(() => Move(service, new Go(track.Id, "a.flac", folder)));
        await Assert.ThrowsAsync<ArgumentException>(() => CheckMove(service, new Go(track.Id, "a.flac", folder)));

        Assert.True(before.SameAs(await Capture()));
    }

    [SkippableFact]
    public async Task ALinkThatLeadsOut_AReservedName_AndADeadLink_KeepTheFile()
    {
        Skip.If(System.OperatingSystem.IsWindows(), "Links need rights on Windows");
        var service = await StartWith();
        var track = await Track("Gallileo");
        var outside = Directory.CreateDirectory(_root + "-outside").FullName;
        try
        {
            var inner = Directory.CreateDirectory(Path.Combine(outside, "Sub", "Inner")).FullName;
            Directory.CreateSymbolicLink(At("Out"), Path.GetDirectoryName(inner)!);
            // Links whose own path goes through the one that leads out
            Directory.CreateSymbolicLink(At("Through"), At("Out/Inner"));
            Directory.CreateSymbolicLink(At("Up"), At("Out") + "/..");
            var before = await Capture();
            Directory.CreateSymbolicLink(At("Drive"), "/nowhere/drive");

            foreach (var folder in new[] { "Out", "Out/New", "Through", "Through/New", "Up" })
            {
                Assert.Equal(NameProblem.Unreachable, (await CheckMove(service, new Go(track.Id, "a.flac", folder))).Problems[track.Id]);
                Assert.Equal(TagEditService.UnreachableReason, Assert.Single((await Move(service, new Go(track.Id, "a.flac", folder))).Results).Reason);
            }
            Assert.Equal(NameProblem.Unreachable, (await CheckMove(service, new Go(track.Id, "a.flac", "Drive/New"))).Problems[track.Id]);
            // A link to a folder in the same music folder is fine
            Directory.CreateDirectory(At("Real"));
            Directory.CreateSymbolicLink(At("Link"), At("Real"));
            Assert.Empty((await CheckMove(service, new Go(track.Id, "a.flac", "Link/New"))).Problems);
            Directory.Delete(At("Link"));
            Directory.Delete(At("Real"));
            Assert.Equal("Windows cannot use the name Aux/a.flac.", Assert.Single((await Move(service, new Go(track.Id, "a.flac", "Aux"))).Results).Reason);
            Assert.Equal(TagEditService.UnreachableReason, Assert.Single((await Move(service, new Go(track.Id, "a.flac", "Drive/New"))).Results).Reason);

            Assert.Empty(Directory.EnumerateFiles(outside, "*", SearchOption.AllDirectories));
            Assert.Empty(Directory.EnumerateFileSystemEntries(inner));
            File.Delete(At("Drive"));
            Assert.True(before.SameAs(await Capture()));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [SkippableFact]
    public async Task AMusicFolderInsideAnother_KeepsItsFiles()
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        TestDatabase.Context.MusicLibraries.Add(new MusicLibrary { Id = Guid.NewGuid(), LibraryPath = Folder });
        await TestDatabase.Context.SaveChangesAsync();

        await Move(service, await AllTo("New"));

        Assert.StartsWith(InFolder("New"), (await TrackById(track.Id)).AudioFile.FilePath);
        // Emptied into the outer folder's name: the music folder itself is never removed
        await Undo(service);
        Assert.True(Directory.Exists(Folder));
    }

    // MARK: Drives

    /// <summary>An unplugged drive in the music folder leaves its folder, empty, while Coral has tracks there.</summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADriveThatIsAway_IsNeverMadeAnew(bool scanned)
    {
        Ffmpeg.SkipUnlessInstalled();
        var drive = _root + "-drive";
        var service = await Start(folder =>
        {
            Directory.CreateDirectory(At("Drive", "Old"));
            File.Copy(Directory.GetFiles(folder, "01*.flac").First(), At("Drive", "Old", "a.flac"));
            return Task.CompletedTask;
        });
        var track = await Track("Urbain");
        Directory.Move(At("Drive"), drive);
        Directory.CreateDirectory(At("Drive"));
        try
        {
            if (scanned)
                await Rescan();
            var go = new Go(track.Id, "b.flac", "Drive/New");

            Assert.Equal(NameProblem.Unreachable, (await CheckMove(service, go)).Problems[track.Id]);
            Assert.Equal(TagEditService.UnreachableReason, Assert.Single((await Move(service, go)).Results).Reason);
            Assert.Empty(Directory.EnumerateFileSystemEntries(At("Drive")));
            Assert.True(File.Exists(track.AudioFile.FilePath));
        }
        finally
        {
            Directory.Delete(drive, recursive: true);
        }
    }

    [SkippableFact]
    public async Task UndoToADriveThatIsAway_KeepsTheFile_AndWorksWhenItIsBack()
    {
        Ffmpeg.SkipUnlessInstalled();
        var drive = _root + "-drive";
        var service = await Start(folder =>
        {
            Directory.CreateDirectory(At("Drive", "Old"));
            foreach (var name in new[] { "a.flac", "b.flac" })
                File.Copy(Directory.GetFiles(folder, "01*.flac").First(), At("Drive", "Old", name));
            return Task.CompletedTask;
        });
        var a = (await Tracks()).Single(t => t.AudioFile.FilePath == At("Drive", "Old", "a.flac"));
        await Move(service, new Go(a.Id, "a.flac", "New"));
        Directory.Move(At("Drive"), drive);
        Directory.CreateDirectory(At("Drive"));

        var undone = (await service.Undo(_user, CancellationToken.None))!;
        Assert.Equal(TagEditService.DriveGoneReason, Assert.Single(undone.Results).Reason);
        Assert.Equal(At("New", "a.flac"), (await TrackById(a.Id)).AudioFile.FilePath);
        Assert.Empty(Directory.EnumerateFileSystemEntries(At("Drive")));

        Directory.Delete(At("Drive"));
        Directory.Move(drive, At("Drive"));
        await Undo(service);
        Assert.Equal(At("Drive", "Old", "a.flac"), (await TrackById(a.Id)).AudioFile.FilePath);
    }

    /// <summary>A drive mounted in the music folder: a link to one inside it stands for the mount, as a test can't mount.</summary>
    [SkippableFact]
    public void AMoveToAnotherDrive_IsNeverACopy()
    {
        Skip.IfNot(System.OperatingSystem.IsLinux() && Directory.Exists("/dev/shm"), "Needs a second drive");
        var here = Directory.CreateDirectory(_root).FullName;
        var there = Directory.CreateDirectory(Path.Combine("/dev/shm", Path.GetFileName(_root))).FullName;
        try
        {
            Skip.If(new DriveInfo(here).TotalSize == new DriveInfo(there).TotalSize, "One drive");
            File.WriteAllText(Path.Combine(here, "a.flac"), "a");
            var steps = new TagSteps(new TagUndoStore(Path.Combine(here, "journal")), new OwnChanges(TimeProvider.System));

            var error = Assert.ThrowsAny<IOException>(() => steps.Rename(Path.Combine(here, "a.flac"), Path.Combine(there, "a.flac")));

            Assert.True(TagEditService.IsOtherDrive(error));
            Assert.Empty(Directory.EnumerateFileSystemEntries(there));
            Assert.Equal("a", File.ReadAllText(Path.Combine(here, "a.flac")));
        }
        finally
        {
            Directory.Delete(there, recursive: true);
        }
    }

    // MARK: Stops

    /// <summary>After a file's rename and before the database: the next start puts every file and the cover back.</summary>
    [SkippableTheory]
    [InlineData(false, "database", 1)]
    [InlineData(true, "database", 1)]
    [InlineData(false, "database", 3)]
    [InlineData(true, "database", 2)]
    [InlineData(false, "rename", 1)]
    [InlineData(false, "remove folder", 1)]
    public async Task AStopInAMove_PutsTheAlbumBack(bool stopTheUndo, string step, int time)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (service, _) = await AlbumWithPlaylist();
        var album = await OneAlbum();
        var before = await Capture();
        var move = await AllTo("Neptune/Discovery");
        if (stopTheUndo)
            await Move(service, move);

        await Assert.ThrowsAsync<StepStopped>(() => stopTheUndo
            ? Service(StopAt(step, time)).Undo(_user, CancellationToken.None)
            : Move(Service(StopAt(step, time)), move));
        TestDatabase.Context.ChangeTracker.Clear();
        await Service().Recover(CancellationToken.None);
        await Rescan();

        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
        Assert.False(Directory.Exists(At("Neptune")));
        Assert.Equal(album, await OneAlbum());
    }

    /// <summary>A stop before and after every rename, of the music, an Ableton file and the rest: the next start puts all back.</summary>
    [SkippableTheory]
    [InlineData(false, "rename")]
    [InlineData(true, "rename")]
    [InlineData(false, "database")]
    [InlineData(true, "database")]
    public async Task AStopAtAnyFileOfTheFolder_PutsTheAlbumBack(bool stopTheUndo, string step)
    {
        var service = await WithOthers();
        Write((await Tracks())[0].AudioFile.FilePath + ".asd");
        var before = await Capture();
        var move = await AllTo("Neptune/Discovery");
        // Two tracks, an Ableton file and five others
        for (var time = 1; time <= 8; time++)
        {
            if (stopTheUndo)
                await Move(service, move);
            var stopped = Service(StopAt(step, time));
            await Assert.ThrowsAsync<StepStopped>(() => stopTheUndo ? stopped.Undo(_user, CancellationToken.None) : Move(stopped, move));
            TestDatabase.Context.ChangeTracker.Clear();
            await Service().Recover(CancellationToken.None);

            Assert.True(before.SameAs(await Capture()), $"{time}: {(await Capture()).Describe()}");
            Assert.False(Directory.Exists(At("Neptune")));
        }
    }

    /// <summary>The old folder is empty then, while the database still has its track there: no drive that is away.</summary>
    [SkippableFact]
    public async Task AStopAfterTheOnlyFileOfAFolderMoved_IsRecovered_AndBlocksNothing()
    {
        Ffmpeg.SkipUnlessInstalled();
        await Start(folder =>
        {
            Directory.CreateDirectory(At("Alone"));
            File.Copy(Directory.GetFiles(folder, "01*.flac").First(), At("Alone", "a.flac"));
            return Task.CompletedTask;
        });
        var track = (await Tracks()).Single(t => t.AudioFile.FilePath == At("Alone", "a.flac"));
        var before = await Capture();

        await Assert.ThrowsAsync<StepStopped>(() => Move(Service(StopAt("database", 1)), new Go(track.Id, "a.flac", "New")));
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Empty(Directory.EnumerateFileSystemEntries(At("Alone")));
        await Service().Recover(CancellationToken.None);
        await Rescan();

        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
        Assert.False(Directory.Exists(At("New")));
        Assert.Equal(1, (await Service().Save(_user, [Change(track.Id, ("genre", "Dub"))], SaveTarget.Files, CancellationToken.None)).Saved);
    }

    [SkippableFact]
    public async Task AFileDeletedAfterTheStop_BlocksNothing()
    {
        var service = await StartWith("a.flac");
        var (track, other) = (await File_("a.flac"), await Track("Urbain"));
        await Assert.ThrowsAsync<StepStopped>(() => Move(Service(StopAt("database", 1)), new Go(track.Id, "b.flac", null)));
        TestDatabase.Context.ChangeTracker.Clear();
        File.Delete(InFolder("b.flac"));

        Assert.Equal(1, (await service.Save(_user, [Change(other.Id, ("genre", "Dub"))], SaveTarget.Files, CancellationToken.None)).Saved);
    }

    // MARK: A music folder that leaves meanwhile

    /// <summary>
    /// A stop at the second of three files, the drive goes away, and its tracks leave Coral: with their music folder, or
    /// with a scan that finds the drive's folder empty. When all is back, every track has what belonged to it.
    /// </summary>
    [SkippableTheory]
    [InlineData(false, "removed")]
    [InlineData(true, "removed")]
    [InlineData(false, "larger")]
    [InlineData(false, "unplugged")]
    [InlineData(true, "unplugged")]
    public async Task ACutOffMove_WhoseTracksLeftCoral_GivesEverythingBack(bool stopTheUndo, string how)
    {
        Ffmpeg.SkipUnlessInstalled();
        var away = _root + "-away";
        try
        {
            var (service, ids) = await InHouse(how);
            var album = await Favourite();
            var before = await Capture();
            var move = await AllTo(how == "unplugged" ? "House/New" : "New");
            if (stopTheUndo)
                await Move(service, move);
            await Assert.ThrowsAsync<StepStopped>(() => stopTheUndo
                ? Service(StopAt("database", 2)).Undo(_user, CancellationToken.None)
                : Move(Service(StopAt("database", 2)), move));
            TestDatabase.Context.ChangeTracker.Clear();

            Directory.Move(At("House"), away);
            Directory.CreateDirectory(At("House"));
            await Service().Recover(CancellationToken.None);
            if (how == "unplugged")
                await Scan();
            else
            {
                Service().SetAside(_library.LibraryPath);
                await Indexer().RemoveLibrary(_library);
                TestDatabase.Context.ChangeTracker.Clear();
                Assert.Empty(await Tracks());
                // Not held up by the change that waits
                Assert.NotNull(await Service().Save(_user, [], SaveTarget.Files, CancellationToken.None));
            }
            Assert.False(await TestDatabase.Context.TrackPlays.AnyAsync(p => ids.Contains(p.TrackId)));

            Directory.Delete(At("House"));
            Directory.Move(away, At("House"));
            if (how != "unplugged")
            {
                _library = new MusicLibrary { Id = Guid.NewGuid(), LibraryPath = how == "larger" ? _root : At("House"), LastScan = DateTime.MinValue };
                TestDatabase.Context.MusicLibraries.Add(_library);
                await TestDatabase.Context.SaveChangesAsync();
            }
            await Service().Recover(CancellationToken.None);
            await Scan();

            Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
            Assert.Equal(album, await OneAlbum());
            Assert.True(await IsFavourite(album));
            Assert.Equal(ids.Count, await TestDatabase.Context.TrackPlays.CountAsync(p => ids.Contains(p.TrackId)));
            Assert.Empty(_undo.All().Where(r => !r.Record.Finished));
        }
        finally
        {
            foreach (var folder in new[] { away, _root + "-journal" }.Where(Directory.Exists))
                Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The album in House, which is the music folder itself, or a drive in it. Without an album artist: found by its folder.</summary>
    private async Task<(TagEditService Service, List<Guid> Ids)> InHouse(string how)
    {
        var (_, first) = await AlbumWithPlaylist();
        File.Copy(Directory.GetFiles(Folder, "02*.flac").First(), InFolder("03 - Third.flac"));
        await Rescan();
        var third = (await Tracks()).Single(t => !first.Contains(t.Id)).Id;
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { Id = Guid.NewGuid(), UserId = _user, TrackId = third, PlayedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        Directory.CreateDirectory(At("House"));
        await Retag(Folder, (t, _) => t.AlbumArtist = "");
        await Move(Service(), await AllTo("House/Neptune - Discovery"));
        await Rescan();
        JournalElsewhere();
        if (how == "unplugged")
            // A music folder without any music file is away as a whole
            await File.WriteAllTextAsync(At("other.mp3"), "no music");
        else
        {
            await TestDatabase.Context.MusicLibraries.Where(l => l.Id == _library.Id).ExecuteUpdateAsync(set => set.SetProperty(l => l.LibraryPath, At("House")));
            _library.LibraryPath = At("House");
        }
        TestDatabase.Context.ChangeTracker.Clear();
        return (Service(), (await Tracks()).Select(t => t.Id).ToList());
    }

    /// <summary>Another file was at the path once: what Coral remembers of it stays where it is.</summary>
    [SkippableFact]
    public async Task TheMemoryOfAnotherFileAtThePath_Stays()
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        TestDatabase.Context.RememberedTracks.Add(new RememberedTrack
        {
            Id = Guid.NewGuid(), FilePath = track.AudioFile.FilePath, FileSizeInBytes = 1, Title = "Another", Artist = "", Analysis = "{}", Plays = "[]", HiddenBy = "[]",
        });
        await TestDatabase.Context.SaveChangesAsync();

        await Move(service, new Go(track.Id, "a.flac", "New"));

        Assert.Equal(track.AudioFile.FilePath, (await TestDatabase.Context.RememberedTracks.AsNoTracking().SingleAsync()).FilePath);
    }

    [SkippableFact]
    public async Task AMusicFolderThatIsBeingRemoved_TakesNoMove()
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        await TestDatabase.Context.MusicLibraries.ExecuteUpdateAsync(set => set.SetProperty(l => l.Removing, true));

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => Move(service, new Go(track.Id, "a.flac", "New")));

        Assert.Equal("Coral doesn’t have this music folder.", refused.Message);
        Assert.True(File.Exists(track.AudioFile.FilePath));
    }
}
