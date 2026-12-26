using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Tagging;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>Tag to filename: real files in a music folder get new names, and the library follows.</summary>
public partial class TagEditServiceTests
{
    private static string NameOf(Track track) => Path.GetFileName(track.AudioFile.FilePath);

    private Task<TagsSaveResultDto> Rename(TagEditService service, params (Guid Id, string Name)[] names) =>
        service.Rename(_user, names.Select(n => new TrackNameDto(n.Id, n.Name)).ToList(), CancellationToken.None);

    private static Task<NamesCheckDto> Check(TagEditService service, params (Guid Id, string Name)[] names) =>
        service.CheckNames(names.Select(n => new TrackNameDto(n.Id, n.Name)).ToList(), CancellationToken.None);

    /// <summary>The album's two files and more, by name: "a.flac" is a copy of its first file.</summary>
    private async Task<TagEditService> StartWith(params string[] more)
    {
        Ffmpeg.SkipUnlessInstalled();
        return await Start(folder =>
        {
            foreach (var name in more)
                File.Copy(Directory.GetFiles(folder, "01*.flac").First(), Path.Combine(folder, name));
            return Task.CompletedTask;
        });
    }

    private async Task<Track> File_(string name) =>
        await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).FirstAsync(t => t.AudioFile.FilePath == Path.Combine(Folder, name));

    private string[] OnDisk() => Directory.GetFiles(Folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();

    [SkippableFact]
    public async Task ARenamedAlbum_KeepsItsBytesIdsPlaysAndPlaylists_AlsoAfterARescan_AndUndoGivesTheNamesBack()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (service, ids) = await AlbumWithPlaylist();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { Id = Guid.NewGuid(), UserId = _user, AlbumId = await OneAlbum() });
        await TestDatabase.Context.SaveChangesAsync();
        var album = await OneAlbum();
        var before = await Capture();
        var names = ids.Select((id, i) => (id, $"{i} née Ænima.flac")).ToArray();

        var result = await Rename(service, names);
        await Rescan();

        Assert.Equal(ids.Count, result.Saved);
        Assert.True(result.CanUndo);
        var after = await Capture();
        Assert.Equal((before.PlaylistRows, before.Plays), (after.PlaylistRows, after.Plays));
        Assert.Equal(before.Others.Keys, after.Others.Keys);
        foreach (var (id, name) in names)
        {
            Assert.Equal(Path.Combine(Folder, name), after.Tracks[id].Path);
            Assert.Equal(before.Tracks[id].Bytes, after.Tracks[id].Bytes);
        }
        Assert.Equal(album, await OneAlbum());
        Assert.True(await TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters().AnyAsync(f => f.UserId == _user && f.AlbumId == album));

        await Undo(service);
        Assert.True(before.SameAs(await Capture()));
    }

    /// <summary>Ableton finds "tune.flac.asd" by its tune's name: it gets the new one, in its folder and in another.</summary>
    [SkippableTheory]
    [InlineData(null)]
    [InlineData("New")]
    public async Task AnAbletonFile_GetsItsTunesName(string? folder)
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        var asd = track.AudioFile.FilePath + ".asd";
        await File.WriteAllTextAsync(asd, "warp");
        var there = Path.Combine(folder == null ? Folder : At(folder), "one.flac.asd");

        var result = await Move(service, new Go(track.Id, "one.flac", folder));

        Assert.Equal((1, 1), (result.Saved, result.Results.Count));
        Assert.Equal("warp", await File.ReadAllTextAsync(there));
        Assert.False(File.Exists(asd));
        // Ableton opened the tune meanwhile
        await File.WriteAllTextAsync(there, "warped again");
        await Undo(service);
        Assert.Equal("warped again", await File.ReadAllTextAsync(asd));
        Assert.False(File.Exists(there));
    }

    [SkippableFact]
    public async Task AnAbletonFileWhoseNewNameIsTaken_Stays_AndIsNamed()
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        await File.WriteAllTextAsync(track.AudioFile.FilePath + ".asd", "warp");
        await File.WriteAllTextAsync(InFolder("one.flac.asd"), "another");

        var result = await Rename(service, (track.Id, "one.flac"));

        Assert.Equal(1, result.Saved);
        Assert.Equal("Another file is named one.flac.asd.", Assert.Single(result.Results, r => r.Outcome == FileOutcome.NotSaved).Reason);
        Assert.Equal("another", await File.ReadAllTextAsync(InFolder("one.flac.asd")));
        Assert.Equal("warp", await File.ReadAllTextAsync(track.AudioFile.FilePath + ".asd"));
    }

    [SkippableFact]
    public async Task ACueFileNextToTheTracks_KeepsItsNameAndBytes()
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        // Named after the track, and it names the track's file
        var cue = Path.ChangeExtension(track.AudioFile.FilePath, ".cue");
        await File.WriteAllTextAsync(cue, $"FILE \"{NameOf(track)}\" WAVE\r\n  TRACK 01 AUDIO\r\n");
        var bytes = await File.ReadAllBytesAsync(cue);

        async Task IsTheSame()
        {
            Assert.Equal(cue, Assert.Single(Directory.GetFiles(Folder, "*.cue")));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(cue));
        }

        Assert.Equal(1, (await Rename(service, (track.Id, "one.flac"))).Saved);
        await IsTheSame();
        await Undo(service);
        await IsTheSame();
    }

    [SkippableFact]
    public async Task ANameAnotherFileHas_AlsoInOtherCase_IsNeverTaken()
    {
        var service = await StartWith("Tide.flac");
        // Not in the library: Coral has never read it
        await File.WriteAllTextAsync(InFolder("notes.flac"), "someone's");
        var (one, two) = (await Track("Gallileo"), await Track("Urbain"));
        var before = await Capture();

        var check = await Check(service, (one.Id, "tide.flac"), (two.Id, "NOTES.flac"));
        var result = await Rename(service, (one.Id, "tide.flac"), (two.Id, "NOTES.flac"));

        Assert.Equal([NameProblem.Taken, NameProblem.Taken], check.Problems.Values);
        Assert.Equal(["Another file is named NOTES.flac.", "Another file is named tide.flac."], result.Results.Select(r => r.Reason!).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(0, result.Saved);
        Assert.True(before.SameAs(await Capture()));
    }

    /// <summary>A file another program makes between the check and the rename.</summary>
    [SkippableFact]
    public async Task AFileMadeJustBeforeTheRename_IsNotOverwritten()
    {
        await StartWith();
        var track = await Track("Gallileo");
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System));
        steps.At = (step, _) =>
        {
            if (step == "rename" && !File.Exists(InFolder("new.flac")))
                File.WriteAllText(InFolder("new.flac"), "someone's");
        };

        var result = await Rename(Service(steps), (track.Id, "new.flac"));

        Assert.Equal("Another file is named new.flac.", Assert.Single(result.Results).Reason);
        Assert.Equal("someone's", await File.ReadAllTextAsync(InFolder("new.flac")));
        Assert.True(File.Exists(track.AudioFile.FilePath));
    }

    [SkippableFact]
    public async Task OneNameForTwoFiles_IsRefused()
    {
        var service = await StartWith();
        var (one, two) = (await Track("Gallileo"), await Track("Urbain"));
        var before = await Capture();

        await Assert.ThrowsAsync<ArgumentException>(() => Rename(service, (one.Id, "Tide.flac"), (two.Id, "tide.flac")));

        Assert.True(before.SameAs(await Capture()));
    }

    [SkippableTheory]
    [InlineData("../out.flac")]
    [InlineData("CD1/one.flac")]
    [InlineData(@"CD1\one.flac")]
    [InlineData("..")]
    [InlineData("one.mp3")]
    [InlineData("one:two.flac")]
    [InlineData(".flac")]
    public async Task ANameThatLeavesTheFolderOrTheType_IsRefused(string name)
    {
        var service = await StartWith();
        var track = await Track("Gallileo");
        var before = await Capture();

        await Assert.ThrowsAsync<ArgumentException>(() => Rename(service, (track.Id, name)));
        await Assert.ThrowsAsync<ArgumentException>(() => Check(service, (track.Id, name)));

        Assert.True(before.SameAs(await Capture()));
    }

    [SkippableFact]
    public async Task NamesWindowsOrTheDiskCannotHold_SaySo()
    {
        var service = await StartWith();
        var (one, two) = (await Track("Gallileo"), await Track("Urbain"));

        var check = await Check(service, (one.Id, "con.flac"), (two.Id, new string('a', 251) + ".flac"));

        Assert.Equal(NameProblem.Reserved, check.Problems[one.Id]);
        Assert.Equal(NameProblem.TooLong, check.Problems[two.Id]);
    }

    /// <summary>A file takes the name another one leaves; two that would swap their names keep them.</summary>
    [SkippableFact]
    public async Task AChainIsRenamed_ACircleKeepsItsNames()
    {
        var service = await StartWith("1.flac", "2.flac", "a.flac", "b.flac");
        var (one, two, a, b) = (await File_("1.flac"), await File_("2.flac"), await File_("a.flac"), await File_("b.flac"));
        var before = await Capture();

        var result = await Rename(service, (one.Id, "2.flac"), (two.Id, "3.flac"), (a.Id, "b.flac"), (b.Id, "a.flac"));

        Assert.Equal(2, result.Saved);
        Assert.Equal("2.flac", NameOf(await TrackById(one.Id)));
        Assert.Equal("3.flac", NameOf(await TrackById(two.Id)));
        Assert.Equal("a.flac", NameOf(await TrackById(a.Id)));
        Assert.Equal("b.flac", NameOf(await TrackById(b.Id)));

        await Undo(service);
        Assert.True(before.SameAs(await Capture()));
    }

    [SkippableFact]
    public async Task OnlyTheCaseChanges_AndUndoChangesItBack()
    {
        var service = await StartWith("tide.flac");
        var track = await File_("tide.flac");

        Assert.Empty((await Check(service, (track.Id, "Tide.flac"))).Problems);
        Assert.Equal(1, (await Rename(service, (track.Id, "Tide.flac"))).Saved);
        await Rescan();
        Assert.Contains("Tide.flac", OnDisk());
        Assert.Equal("Tide.flac", NameOf(await TrackById(track.Id)));

        await Undo(service);
        Assert.Contains("tide.flac", OnDisk());
        Assert.DoesNotContain("Tide.flac", OnDisk());
        Assert.Equal("tide.flac", NameOf(await TrackById(track.Id)));
    }

    /// <summary>Two loose files with a picture each are albums of their own, named after their files without a title.</summary>
    [SkippableTheory]
    [InlineData(null)]
    [InlineData("Night Drive")]
    public async Task AFileThatIsAnAlbumOfItsOwn_StaysThatAlbum(string? title)
    {
        Ffmpeg.SkipUnlessInstalled();
        var mixes = Path.Combine(_root, "Radio Mixes");
        var service = await Start(async folder =>
        {
            Directory.CreateDirectory(mixes);
            foreach (var colour in new[] { "blue", "yellow" })
            {
                var file = Path.Combine(mixes, $"{colour}.flac");
                File.Copy(Directory.GetFiles(folder, "01*.flac").First(), file);
                var tags = new ATL.Track(file) { Album = "", AlbumArtist = "", Title = title ?? "" };
                tags.EmbeddedPictures.Clear();
                tags.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(await Colour(colour), ATL.PictureInfo.PIC_TYPE.Front));
                tags.Save();
            }
        });
        var track = await TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.AudioFile).Include(t => t.Album)
            .FirstAsync(t => t.AudioFile.FilePath == Path.Combine(mixes, "blue.flac"));
        Assert.Equal(title ?? "blue", track.Album.Name);
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { Id = Guid.NewGuid(), UserId = _user, AlbumId = track.AlbumId });
        await TestDatabase.Context.SaveChangesAsync();

        async Task IsAlbum(string name)
        {
            await Rescan();
            var album = await TestDatabase.Context.Albums.AsNoTracking().SingleAsync(a => a.Id == track.AlbumId);
            Assert.Equal(track.AlbumId, (await TrackById(track.Id)).AlbumId);
            Assert.Equal(title ?? name, album.Name);
            Assert.Contains((title ?? name).ToLowerInvariant(), album.SearchText);
            Assert.True(await TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters().AnyAsync(f => f.AlbumId == track.AlbumId));
        }

        await Rename(service, (track.Id, "Harbour.flac"));
        await IsAlbum("Harbour");
        await Undo(service);
        await IsAlbum("blue");
    }

    /// <summary>A file in two music folders has two tracks: it is renamed once, and both follow it.</summary>
    [SkippableFact]
    public async Task AFileInTwoMusicFolders_KeepsBothTracks()
    {
        var service = await StartWith();
        var first = await Track("Gallileo");
        var second = new Track
        {
            Id = Guid.NewGuid(), Title = first.Title, AlbumId = first.AlbumId,
            AudioFile = new AudioFile
            {
                FilePath = first.AudioFile.FilePath, AudioMetadataId = first.AudioFile.AudioMetadataId,
                Library = new MusicLibrary { LibraryPath = Folder },
            },
        };
        TestDatabase.Context.Tracks.Add(second);
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        var result = await Rename(service, (first.Id, "one.flac"), (second.Id, "one.flac"));

        Assert.Equal(1, result.Saved);
        Assert.Contains("one.flac", OnDisk());
        Assert.Equal("one.flac", NameOf(await TrackById(first.Id)));
        Assert.Equal("one.flac", NameOf(await TrackById(second.Id)));
    }

    [SkippableFact]
    public async Task AWavFile_IsRenamed()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(async album => File.Move(await TagFixtures.Wav(album), Path.Combine(album, "Tone.wav")));
        var wav = await File_("Tone.wav");

        Assert.Equal(1, (await Rename(service, (wav.Id, "Low tone.wav"))).Saved);

        Assert.Equal("Low tone.wav", NameOf(await TrackById(wav.Id)));
    }

    /// <summary>The editor must not take the name of an untitled file for its title.</summary>
    [SkippableFact]
    public async Task AWavFileWithoutATitle_HasNone()
    {
        Ffmpeg.SkipUnlessInstalled();
        var service = await Start(folder =>
        {
            using var writer = new BinaryWriter(File.Create(Path.Combine(folder, "bare.wav")));
            writer.Write("RIFF"u8); writer.Write(36 + 176400); writer.Write("WAVEfmt "u8); writer.Write(16);
            writer.Write((short)1); writer.Write((short)2); writer.Write(44100); writer.Write(176400); writer.Write((short)4); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(176400); writer.Write(new byte[176400]);
            return Task.CompletedTask;
        });

        var tags = (await service.GetTags((await File_("bare.wav")).Id, CancellationToken.None))!;

        Assert.DoesNotContain(tags.Tags, t => t.Key == TagKeys.Title);
    }

    [SkippableFact]
    public async Task UndoWhenTheOldNameIsTaken_KeepsTheNewName_AndSaysWhy()
    {
        var service = await StartWith("tide.flac");
        var track = await File_("tide.flac");
        await Rename(service, (track.Id, "new.flac"));
        await File.WriteAllTextAsync(InFolder("Tide.flac"), "someone's");

        var undone = (await service.Undo(_user, CancellationToken.None))!;

        Assert.Equal("Another file is named tide.flac.", Assert.Single(undone.Results).Reason);
        Assert.Equal("someone's", await File.ReadAllTextAsync(InFolder("Tide.flac")));
        Assert.Equal("new.flac", NameOf(await TrackById(track.Id)));

        // It is free again: a second Undo gives the name back
        File.Delete(InFolder("Tide.flac"));
        await Undo(service);
        Assert.Equal("tide.flac", NameOf(await TrackById(track.Id)));
    }

    [SkippableFact]
    public async Task UndoAfterTheTagsChanged_StillGivesTheNameBack()
    {
        var service = await StartWith("tide.flac");
        var track = await File_("tide.flac");
        await Rename(service, (track.Id, "new.flac"));
        await new TagWriter(Microsoft.Extensions.Logging.Abstractions.NullLogger<TagWriter>.Instance).WriteAsync(InFolder("new.flac"),
            new TagChanges(new Dictionary<string, string?> { ["genre"] = "Dub" }), null, CancellationToken.None);

        await Undo(service);

        Assert.Equal("Dub", TagWriter.Read(InFolder("tide.flac"))!["genre"]);
        Assert.Equal("tide.flac", NameOf(await TrackById(track.Id)));
    }

    /// <summary>
    /// A Mac's HFS+ drive lists "é" as "e" and an accent. Here the file gets that spelling right after its rename: the
    /// library takes it, so a scan keeps the track, and Undo and a start after a stop find the file.
    /// </summary>
    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANameTheDriveSpellsItsOwnWay_KeepsTheTrack(bool stop)
    {
        await StartWith("tide.flac");
        var track = await File_("tide.flac");
        var before = await Capture();
        var (asked, listed) = ("Beyonc\u00e9.flac", "Beyonce\u0301.flac");
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System))
        {
            At = (step, _) =>
            {
                if (step == "rename" && OnDisk().Contains(asked, StringComparer.Ordinal))
                    File.Move(InFolder(asked), InFolder(listed));
                if (step == "database" && stop)
                    throw new StepStopped(step);
            },
        };

        if (stop)
        {
            await Assert.ThrowsAsync<StepStopped>(() => Rename(Service(steps), (track.Id, asked)));
            TestDatabase.Context.ChangeTracker.Clear();
            await Service().Recover(CancellationToken.None);
        }
        else
        {
            Assert.Equal(1, (await Rename(Service(steps), (track.Id, asked))).Saved);
            await Rescan();
            Assert.Equal(listed, NameOf(await TrackById(track.Id)));
            await Undo(Service());
        }
        await Rescan();

        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }

    /// <summary>A stop between a file's rename and the database: the next start puts the old names back, and a scan loses no track.</summary>
    [SkippableTheory]
    [InlineData(false, "new.flac")]
    [InlineData(true, "new.flac")]
    [InlineData(false, "Tide.flac")]
    [InlineData(true, "Tide.flac")]
    public async Task AStopAfterAFileIsRenamed_PutsTheOldNamesBack(bool stopTheUndo, string name)
    {
        var service = await StartWith("tide.flac");
        var (track, other) = (await File_("tide.flac"), await Track("Urbain"));
        var before = await Capture();
        var steps = new TagSteps(_undo, new OwnChanges(TimeProvider.System)) { At = (step, _) => { if (step == "database") throw new StepStopped(step); } };
        if (stopTheUndo)
            await Rename(service, (other.Id, "other.flac"), (track.Id, name));

        await Assert.ThrowsAsync<StepStopped>(() => stopTheUndo
            ? Service(steps).Undo(_user, CancellationToken.None)
            : Rename(Service(steps), (track.Id, name), (other.Id, "other.flac")));
        TestDatabase.Context.ChangeTracker.Clear();
        // The stop came after the file's rename: the library still has its name from before
        Assert.DoesNotContain(NameOf(await TrackById(track.Id)), OnDisk());
        await Service().Recover(CancellationToken.None);
        await Rescan();

        Assert.True(before.SameAs(await Capture()), (await Capture()).Describe());
    }
}
