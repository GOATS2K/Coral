using CliWrap;
using CliWrap.Buffered;
using Coral.Services.Tagging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// The safe write, per format: the changed tags have their new values; every other tag, other apps' data, picture and
/// the audio stay byte for byte; a bad write or a power cut at any step leaves the file as it was.
/// </summary>
public class TagWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"coral-tag-writer-{Guid.NewGuid():N}");
    private readonly TagWriter _writer;

    public TagWriterTests()
    {
        Directory.CreateDirectory(_directory);
        _writer = new TagWriter(NullLogger<TagWriter>.Instance);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_directory, recursive: true);
    }

    public static TheoryData<string> Formats => new() { "flac", "ogg", "opus", "mp3-2", "mp3-3", "mp3-4", "wav", "aiff", "aac", "alac" };

    private async Task<string> Make(string format) => format switch
    {
        "flac" => await TagFixtures.Flac(_directory),
        "ogg" => await TagFixtures.Ogg(_directory, "vorbis", "a.ogg"),
        "opus" => await TagFixtures.Ogg(_directory, "opus", "a.opus"),
        "mp3-2" => await TagFixtures.Mp3(_directory, 2),
        "mp3-3" => await TagFixtures.Mp3(_directory, 3),
        "mp3-4" => await TagFixtures.Mp3(_directory, 4),
        "wav" => await TagFixtures.Tagged(_directory, aiff: false, bits: 24),
        "aiff" => await TagFixtures.Tagged(_directory, aiff: true, bits: 16),
        "aac" => await TagFixtures.Mp4(_directory, new()),
        "alac" => await TagFixtures.Mp4(_directory, new("first", Codec: "alac")),
        _ => throw new ArgumentException(format),
    };

    private static Dictionary<string, string?> Changes(params (string Key, string? Value)[] changes) =>
        changes.ToDictionary(c => c.Key, c => c.Value);

    private Task<TagWriteResult> Write(string path, Dictionary<string, string?> tags) =>
        _writer.WriteAsync(path, new TagChanges(tags), FileStamp.Of(path), CancellationToken.None);

    private static async Task<Dictionary<string, string>> Ffprobe(string path)
    {
        var result = await Cli.Wrap("ffprobe")
            .WithArguments(["-v", "error", "-show_entries", "format_tags:stream_tags", "-of", "default=nw=1", path])
            .ExecuteBufferedAsync();
        return result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'))
            .Where(l => l.StartsWith("TAG:"))
            .Select(l => l[4..].Split('=', 2))
            .GroupBy(p => p[0].ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First()[1]);
    }

    private void NoCopiesLeft() =>
        Assert.Empty(Directory.EnumerateFiles(_directory, "*" + TagWriter.TempSuffix, SearchOption.AllDirectories));

    public static TheoryData<string> CoverFormats => new() { "flac", "ogg", "opus", "mp3-2", "mp3-3", "mp3-4", "mp3-none", "wav", "aiff" };

    /// <summary>A new cover, then none: the back cover, every tag, Serato's data and the audio stay; Undo's bytes too.</summary>
    [SkippableTheory]
    [MemberData(nameof(CoverFormats))]
    public async Task Cover_AddedReplacedAndRemoved_ChangesNothingElse(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = format == "mp3-none" ? await TagFixtures.BareMp3File(_directory) : await Make(format);
        var before = TagWriter.Read(path)!;
        var hash = await new FfmpegAudioHash().HashAsync(path, CancellationToken.None);
        var snapshot = TagWriter.Snapshot(path)!;
        var back = new FilePicture(4, "image/png", "", await TagFixtures.Picture(_directory, "gray"));
        var blue = new FilePicture(3, "image/png", "", await TagFixtures.Picture(_directory, "blue"), 8, 8);
        var green = new FilePicture(3, "image/png", "", await TagFixtures.Picture(_directory, "green", "900x900"), 900, 900);

        // The fixture's front cover gives way to a back cover alone: then a front cover is added, replaced and removed
        await Cover(back, back);
        await Cover(blue, back, blue);
        await Cover(green, back, green);
        await Cover(null, back);

        var copy = TagWriter.CopyNameFor(path);
        Assert.True((await _writer.RestoreCopyAsync(path, copy, snapshot, null, CancellationToken.None)).Ok);
        TagWriter.Swap(copy, path);
        Assert.Equal(snapshot, TagWriter.Snapshot(path)!);

        async Task Cover(FilePicture? cover, params FilePicture[] expected)
        {
            var result = await _writer.WriteAsync(path, new TagChanges(new Dictionary<string, string?>(), new CoverChange(cover)), null, CancellationToken.None);
            Assert.True(result.Ok, $"{result.Outcome} {result.Detail}");
            var now = TagWriter.Read(path)!;
            Assert.Equal(expected.Select(p => p.Type), now.Pictures.Select(p => p.Type));
            Assert.All(expected.Zip(now.Pictures), p => Assert.Equal(p.First.Data, p.Second.Data));
            Assert.Equal(before.Tags, now.Tags);
            Assert.Equal(before.AppData.Select(a => Convert.ToHexString(a.Data)), now.AppData.Select(a => Convert.ToHexString(a.Data)));
            Assert.Equal(hash, await new FfmpegAudioHash().HashAsync(path, CancellationToken.None));
            await Ffprobe(path);
            NoCopiesLeft();
        }
    }

    /// <summary>Two front covers become one, in the first one's place.</summary>
    [SkippableFact]
    public async Task Cover_TakesThePlaceOfEveryFrontCover()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Mp3(_directory, 3, repeated: true);
        var blue = new FilePicture(3, "image/png", "", await TagFixtures.Picture(_directory, "blue"));

        var result = await _writer.WriteAsync(path, new TagChanges(Changes(("title", "x")), new CoverChange(blue)), null, CancellationToken.None);

        Assert.True(result.Ok, result.Detail);
        Assert.Equal(blue.Data, Assert.Single(TagWriter.Read(path)!.Pictures).Data);
        Assert.Equal("x", TagWriter.Read(path)!["title"]);
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Write_ChangesOnlyWhatWasAsked(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);
        var before = TagWriter.Read(path)!;
        var hash = await new FfmpegAudioHash().HashAsync(path, CancellationToken.None);

        var result = await Write(path, Changes(("title", "Sun Song ✦"), ("genre", null), ("energy", "high"), ("album", "Orbits (Deluxe)")));

        Assert.Equal(TagWriteOutcome.Written, result.Outcome);
        var after = TagWriter.Read(path)!;
        Assert.Equal("Sun Song ✦", after["title"]);
        Assert.Equal("Orbits (Deluxe)", after["album"]);
        Assert.Equal("high", after["energy"]);
        Assert.Null(after["genre"]);
        foreach (var tag in before.Tags.Where(t => t.Key is not ("title" or "genre" or "album")))
            Assert.Equal(tag.Value, after[tag.Key]);
        Assert.Equal(before.AppData.Select(a => Convert.ToHexString(a.Data)), after.AppData.Select(a => Convert.ToHexString(a.Data)));
        Assert.Equal(before.Pictures.Select(p => Convert.ToHexString(p.Data)), after.Pictures.Select(p => Convert.ToHexString(p.Data)));
        Assert.Equal(hash, await new FfmpegAudioHash().HashAsync(path, CancellationToken.None));

        // Another reader sees it too
        var probe = await Ffprobe(path);
        Assert.Equal("Sun Song ✦", probe["title"]);
        Assert.Equal("Sun Song ✦", Coral.Services.Indexer.AtlFile.Read(path).Title);
        NoCopiesLeft();
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Write_OtherAppsDataStaysByteForByte(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);
        var before = TagWriter.Read(path)!;
        Assert.NotEmpty(before.AppData);

        await Write(path, Changes(("artist", "Other Band")));

        var after = TagWriter.Read(path)!;
        Assert.Equal(before.AppData.Count, after.AppData.Count);
        foreach (var (x, y) in before.AppData.Zip(after.AppData))
        {
            Assert.Equal(x.Name, y.Name);
            Assert.Equal(x.Data, y.Data);
        }
    }

    [SkippableTheory]
    [InlineData("flac", "2021-05")]
    [InlineData("flac", "2021-05-14")]
    [InlineData("ogg", "2021-05")]
    [InlineData("opus", "2021-05-14")]
    [InlineData("mp3-4", "2021-05")]
    [InlineData("mp3-3", "2021-05-14")]
    [InlineData("mp3-2", "2021-05-14")]
    [InlineData("mp3-3", "2021")]
    public async Task Write_KeepsTheWholeDate(string format, string date)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);

        Assert.True((await Write(path, Changes(("date", date)))).Ok);

        Assert.Equal(date, TagWriter.Read(path)!["date"]);
        Assert.Equal(int.Parse(date[..4]), Coral.Services.Indexer.AtlFile.Read(path).Year);
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Write_AnotherTag_LeavesAFullDateAlone(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);
        var date = TagWriter.Read(path)!["date"];

        await Write(path, Changes(("title", "Another")));

        Assert.Equal(date, TagWriter.Read(path)!["date"]);
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Write_TrackNumberKeepsItsTotal(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);
        Assert.Equal("3", TagWriter.Read(path)!["track"]);
        Assert.Equal("12", TagWriter.Read(path)!["tracktotal"]);

        await Write(path, Changes(("track", "4")));
        Assert.Equal("4", TagWriter.Read(path)!["track"]);
        Assert.Equal("12", TagWriter.Read(path)!["tracktotal"]);

        await Write(path, Changes(("tracktotal", "13")));
        Assert.Equal("4", TagWriter.Read(path)!["track"]);
        Assert.Equal("13", TagWriter.Read(path)!["tracktotal"]);
        Assert.Equal(4, Coral.Services.Indexer.AtlFile.Read(path).TrackNumber);
    }

    [SkippableTheory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Write_Mp3_WithTheTotalInTwoTags_KeepsThemTheSame(int version)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Mp3(_directory, version, totals: true);

        await Write(path, Changes(("track", "4")));
        await AssertTotals("4/12", "12");

        await Write(path, Changes(("tracktotal", "13")));
        await AssertTotals("4/13", "13");

        await Write(path, Changes(("tracktotal", null)));
        await AssertTotals("4", null);

        async Task AssertTotals(string track, string? total)
        {
            var tags = await Ffprobe(path);
            Assert.Equal(track, tags["track"]);
            Assert.Equal(total, tags.GetValueOrDefault("tracktotal"));
        }
    }

    [SkippableTheory]
    [InlineData("mp3-3")]
    [InlineData("aac")]
    public async Task Write_ATotalWithoutANumber_IsKept(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);

        var result = await Write(path, Changes(("track", null)));

        Assert.True(result.Ok, result.Detail);
        Assert.Null(TagWriter.Read(path)!["track"]);
        Assert.Equal("12", TagWriter.Read(path)!["tracktotal"]);
    }

    [SkippableTheory]
    [InlineData("flac", "01")]
    [InlineData("mp3-3", "01")]
    [InlineData("aac", "1")]
    public async Task Write_ANumberWithAZero_IsAsTheFormatStoresIt(string format, string stored)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);

        var result = await Write(path, Changes(("track", "01")));

        Assert.True(result.Ok, result.Detail);
        Assert.Equal(stored, TagWriter.Read(path)!["track"]);
        Assert.Equal(1, Coral.Services.Indexer.AtlFile.Read(path).TrackNumber);
    }

    [SkippableFact]
    public async Task Write_Mp3_AFullUnsynchronisedTag_IsReadAndWritten()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.UnsynchronisedMp3(_directory);
        Assert.Equal("Moon Song", TagWriter.Read(path)!["title"]);

        Assert.Equal(TagWriteOutcome.Written, (await Write(path, Changes(("title", "Sun Song")))).Outcome);

        Assert.Equal("Sun Song", TagWriter.Read(path)!["title"]);
        Assert.Equal("Sun Song", (await Ffprobe(path))["title"]);
    }

    [SkippableFact]
    public async Task Read_Mp3_WithADamagedPicture_SaysTheTagIsDamaged()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.DamagedPictureMp3(_directory);

        Assert.Throws<InvalidDataException>(() => TagWriter.Read(path));
    }

    [SkippableFact]
    public async Task Write_Mp3_KeepsTheId3VersionAndTheId3v1Tag()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Mp3(_directory, 3, v1: true);

        await Write(path, Changes(("title", "Sun Song"), ("track", "5")));

        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(3, bytes[3]);
        var v1 = bytes[^128..];
        Assert.Equal("TAG"u8.ToArray(), v1[..3]);
        Assert.Equal("Sun Song", System.Text.Encoding.Latin1.GetString(v1, 3, 30).TrimEnd('\0'));
        Assert.Equal(5, v1[126]);
        Assert.Equal("Moon Band", System.Text.Encoding.Latin1.GetString(v1, 33, 30).TrimEnd('\0'));
    }

    [SkippableFact]
    public async Task Write_Mp3_KeepsBinaryFramesThatAtlWouldCut()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Mp3(_directory, 3);
        var priv = TagWriter.Read(path)!.AppData.Single(a => a.Name == "PRIV").Data;

        await Write(path, Changes(("title", "Sun Song")));

        Assert.Equal(priv, TagWriter.Read(path)!.AppData.Single(a => a.Name == "PRIV").Data);
        // The comment with a description (iTunNORM) is other apps' data, and stays
        Assert.Contains(TagWriter.Read(path)!.AppData, a => a.Name == "COMM");
        Assert.Equal("A comment", TagWriter.Read(path)!["comment"]);
    }

    /// <summary>A tag stored as a frame and as a TXXX of the same name (TSRC and TXXX:ISRC) is changed and removed as one.</summary>
    [SkippableTheory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Write_Mp3_ATagInTwoPlaces_ChangesAndGoesAsOne(int version)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Mp3(_directory, version, repeated: true);
        Assert.Equal("XX-AAA-21-00001; XX-AAA-21-00002", TagWriter.Read(path)!["isrc"]);

        Assert.True((await Write(path, Changes(("isrc", "XX-AAA-21-00003")))).Ok);
        Assert.Equal("XX-AAA-21-00003", TagWriter.Read(path)!["isrc"]);

        Assert.True((await Write(path, Changes(("isrc", null)))).Ok);
        Assert.Null(TagWriter.Read(path)!.Tags.FirstOrDefault(t => t.Key == "isrc"));
    }

    [SkippableFact]
    public async Task Write_Mp3_Label_SetsTpub()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Mp3(_directory, 4);
        Assert.Equal("Tide Records", TagWriter.Read(path)!["label"]);

        await Write(path, Changes(("label", "Wave Records"), ("catalognumber", "WAVE001")));

        var probe = await Ffprobe(path);
        Assert.Equal("Wave Records", probe["publisher"]);
        Assert.Equal("WAVE001", TagWriter.Read(path)!["catalognumber"]);
    }

    [SkippableTheory]
    [InlineData("flac")]
    [InlineData("mp3-3")]
    public async Task Write_RemovingALongTag_GivesTheSpaceBack(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);
        var big = new string('x', 3 * 1024 * 1024);
        Assert.True((await Write(path, Changes(("comment", big)))).Ok);
        var withTag = new FileInfo(path).Length;

        Assert.True((await Write(path, Changes(("comment", null)))).Ok);

        Assert.True(new FileInfo(path).Length < withTag - big.Length + 64 * 1024, $"{new FileInfo(path).Length} of {withTag}");
    }

    /// <summary>A folder where Coral may not make files: an error at once, never "in use" and a wait.</summary>
    [SkippableFact]
    public async Task Write_InAFolderCoralMayNotWriteIn_SaysSo()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(OperatingSystem.IsWindows(), "The test locks the folder with a Unix file mode");
        var folder = Path.Combine(_directory, "locked");
        Directory.CreateDirectory(folder);
        var path = await TagFixtures.Flac(folder);
        var before = await File.ReadAllBytesAsync(path);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Skip.If(CanWriteIn(folder), "Runs as a user who may write anywhere");
            var result = await Write(path, Changes(("title", "Sun Song")));

            Assert.Equal(TagWriteOutcome.NoAccess, result.Outcome);
            Assert.Equal(TagEditService.NoAccessReason, TagEditService.Reason(result));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        NoCopiesLeft();
    }

    private static bool CanWriteIn(string folder)
    {
        try
        {
            File.WriteAllText(Path.Combine(folder, "probe"), "");
            File.Delete(Path.Combine(folder, "probe"));
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A file name of 255 bytes, the most a name can have: its copy still fits.</summary>
    [SkippableFact]
    public async Task Write_AFileWithTheLongestName_IsWritten()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make("flac");
        var longest = Path.Combine(_directory, new string('a', 250) + ".flac");
        File.Move(path, longest);

        Assert.True((await Write(longest, Changes(("title", "Sun Song")))).Ok);
        Assert.Equal("Sun Song", TagWriter.Read(longest)!["title"]);
    }

    [SkippableFact]
    public async Task Write_KeepsThePermissions()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.If(OperatingSystem.IsWindows(), "Windows has no Unix file mode");
        var path = await Make("flac");
        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
        File.SetUnixFileMode(path, mode);

        Assert.True((await Write(path, Changes(("title", "Sun Song")))).Ok);

        Assert.Equal(mode, File.GetUnixFileMode(path));
    }

    /// <summary>
    /// Windows: the file's own access rules stay, also a DENY rule and switched-off inheritance, so a file is never
    /// open to more people after a save than before.
    /// </summary>
    [SkippableFact]
    public async Task Write_KeepsTheFilesOwnAccessRules()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.IfNot(OperatingSystem.IsWindows(), "Access rules are Windows'");
        if (!OperatingSystem.IsWindows())
            return;
        var path = await Make("flac");
        var rules = new FileInfo(path).GetAccessControl();
        var everyone = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null);
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        rules.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(everyone,
            // A right Coral never uses on a music file (denying a write right would refuse Coral's own write)
            System.Security.AccessControl.FileSystemRights.ExecuteFile, System.Security.AccessControl.AccessControlType.Deny));
        new FileInfo(path).SetAccessControl(rules);
        var before = new FileInfo(path).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);

        Assert.True((await Write(path, Changes(("title", "Sun Song")))).Ok);

        var after = new FileInfo(path).GetAccessControl();
        Assert.True(after.AreAccessRulesProtected);
        Assert.Equal(before, after.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access));
    }

    /// <summary>Windows and macOS: the date the file was made stays; Windows: an alternate data stream stays.</summary>
    [SkippableFact]
    public async Task Write_KeepsTheCreationDateAndOtherStreams()
    {
        Ffmpeg.SkipUnlessInstalled();
        Skip.IfNot(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "Linux can't set the date a file was made");
        var path = await Make("flac");
        var made = new DateTime(2015, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetCreationTimeUtc(path, made);
        if (OperatingSystem.IsWindows())
            await File.WriteAllTextAsync(path + ":coral.test", "kept");

        Assert.True((await Write(path, Changes(("title", "Sun Song")))).Ok);

        Assert.Equal(made, File.GetCreationTimeUtc(path));
        if (OperatingSystem.IsWindows())
            Assert.Equal("kept", await File.ReadAllTextAsync(path + ":coral.test"));
        Assert.Equal("Sun Song", TagWriter.Read(path)!["title"]);
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Write_BadCopy_LeavesTheFileAsItWas(string format)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(format);
        var original = await File.ReadAllBytesAsync(path);
        _writer.DamageCopy = copy =>
        {
            var bytes = File.ReadAllBytes(copy);
            bytes[format is "wav" or "aiff" ? bytes.Length / 2 : ^200] ^= 0xFF; // in the audio
            File.WriteAllBytes(copy, bytes);
        };

        var result = await Write(path, Changes(("title", "Sun Song")));

        Assert.Equal(TagWriteOutcome.CheckFailed, result.Outcome);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        NoCopiesLeft();
    }

    [SkippableFact]
    public async Task Write_ReadOnlyFile_IsReadOnly()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Flac(_directory);
        var original = await File.ReadAllBytesAsync(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var result = await Write(path, Changes(("title", "Sun Song")));

        Assert.Equal(TagWriteOutcome.ReadOnly, result.Outcome);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [SkippableFact]
    public async Task Write_M4aFile_IsLeftOut()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Wma(_directory);

        var result = await Write(path, Changes(("title", "Sun Song")));

        Assert.Equal(TagWriteOutcome.FormatLeftOut, result.Outcome);
    }

    [SkippableFact]
    public async Task Write_FileChangedSinceItWasRead_IsNotWritten()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Flac(_directory);
        var stamp = FileStamp.Of(path);
        File.SetLastWriteTimeUtc(path, stamp.LastWriteUtc.AddMinutes(1));

        var result = await _writer.WriteAsync(path, new TagChanges(Changes(("title", "x"))), stamp, CancellationToken.None);

        Assert.Equal(TagWriteOutcome.ChangedSince, result.Outcome);
    }

    [Fact]
    public async Task Write_FolderGone_IsDriveGone()
    {
        var path = Path.Combine(_directory, "gone", "a.flac");

        var result = await _writer.WriteAsync(path, new TagChanges(Changes(("title", "x"))), null, CancellationToken.None);

        Assert.Equal(TagWriteOutcome.DriveGone, result.Outcome);
    }

    [SkippableFact]
    public async Task Write_FlacWithPadding_KeepsTheAudioInItsPlace()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Flac(_directory);
        var length = new FileInfo(path).Length;

        await Write(path, Changes(("title", "A")));

        Assert.Equal(length, new FileInfo(path).Length);
    }

    [SkippableFact]
    public async Task Write_KeepsTheNameCaseOfVorbisTags()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await TagFixtures.Flac(_directory);

        await Write(path, Changes(("title", "A")));

        // ffmpeg wrote "mood" in lower case; a line nobody changed keeps its bytes
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.True(bytes.AsSpan().IndexOf("mood=calm"u8) >= 0);
    }
}
