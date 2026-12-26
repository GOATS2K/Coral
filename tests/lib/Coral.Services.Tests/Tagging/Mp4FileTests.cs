using System.Buffers.Binary;
using System.Text;
using Coral.Services.Indexer;
using Coral.Services.Tagging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Coral.Services.Tests.Tagging.TagFixtures;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// M4A files in every layout: after a save each chunk offset points to the same audio, every other atom has its bytes,
/// and Undo gives back the same file. A form Coral can't write is refused and stays.
/// </summary>
public class Mp4FileTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("coral-mp4-").FullName;
    private readonly TagWriter _writer = new(NullLogger<TagWriter>.Instance);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static TagChanges Change(params (string Key, string? Value)[] tags) => new(tags.ToDictionary(t => t.Key, t => t.Value));
    private Task<TagWriteResult> Write(string path, TagChanges changes) => _writer.WriteAsync(path, changes, null, CancellationToken.None);

    private async Task Saved(string path, TagChanges changes)
    {
        var result = await Write(path, changes);
        Assert.True(result.Ok, $"{result.Outcome} {result.Detail}");
    }

    private async Task Undo(string path, byte[] snapshot)
    {
        var copy = TagWriter.CopyNameFor(path);
        var result = await _writer.RestoreCopyAsync(path, copy, snapshot, null, CancellationToken.None);
        Assert.True(result.Ok, $"{result.Outcome} {result.Detail}");
        TagWriter.Swap(copy, path);
    }

    /// <summary>The bytes each chunk offset points to (a chunk can be 4 bytes short).</summary>
    private static List<string> AudioAt(byte[] file) =>
        ChunkOffsets(file).Select(o => Convert.ToHexString(file.AsSpan((int)o, Math.Min(4, file.Length - (int)o)))).ToList();

    private static byte[] Raw(byte[] file, string path) => AtomAt(file, path) is var a ? file[a.Start..a.End] : [];

    private static List<string> TagAtoms(byte[] file)
    {
        var list = AtomAt(file, "moov/udta/meta/ilst");
        return Atoms(file, list.Start + 8, list.End).Select(a => Convert.ToHexString(file[a.Start..a.End])).ToList();
    }

    public static TheoryData<string> Layouts => new(All.Keys);

    private static readonly Dictionary<string, Mp4Layout> All = new()
    {
        ["audio last"] = new(),
        ["audio first"] = new("first"),
        ["audio on both sides"] = new("both"),
        ["free in meta"] = new(FreeInMeta: 40_000),
        ["free behind moov"] = new(FreeBehind: 40_000),
        ["free in both, too small in meta"] = new(FreeInMeta: 10, FreeBehind: 40_000),
        ["free too small"] = new(FreeInMeta: 20, FreeBehind: 8),
        ["audio first, free in meta"] = new("first", FreeInMeta: 2048),
        ["co64"] = new(Wide: true),
        ["co64 on both sides"] = new("both", Wide: true, FreeBehind: 100),
        ["alac"] = new("both", Codec: "alac"),
        ["chapters"] = new(Chapters: true),
        ["chapters on both sides"] = new("both", Chapters: true),
    };

    [SkippableTheory]
    [MemberData(nameof(Layouts))]
    public async Task Write_KeepsTheAudioAndEveryOtherAtom_AndUndoes(string layout)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, All[layout]);
        var before = await File.ReadAllBytesAsync(path);
        var hash = await new FfmpegAudioHash().HashAsync(path, CancellationToken.None);
        var (snapshot, digest, audio, atoms) = (TagWriter.Snapshot(path)!, TagWriter.AudioDigest(path), AudioAt(before), TagAtoms(before));
        Assert.True(audio.Count > 5);
        var large = new FilePicture(3, "image/png", "", [.. await Picture(_directory, "blue", "300x300"), .. new byte[20_000]]);

        TagChanges[] saves =
        [
            Change(("title", "A much longer title " + new string('✦', 3000))),
            Change(("title", "x")),
            new(new Dictionary<string, string?>(), new CoverChange(large)),
            new(new Dictionary<string, string?> { ["comment"] = "New" }, new CoverChange(null)),
        ];
        foreach (var save in saves)
        {
            await Saved(path, save);

            var after = await File.ReadAllBytesAsync(path);
            Assert.Equal(audio, AudioAt(after));
            Assert.Equal(digest, TagWriter.AudioDigest(path));
            Assert.Equal(hash, await new FfmpegAudioHash().HashAsync(path, CancellationToken.None));
            foreach (var atom in new[] { "moov/udta/chpl", "moov/udta/Xtra", "moov/udta/meta/hdlr", "uuid" })
                Assert.Equal(Raw(before, atom), Raw(after, atom));
        }
        // Only the title, the cover and the new comment differ
        var changed = new[] { "A96E616D", "636F7672", "A9636D74" };
        Assert.Equal(atoms.Where(a => !changed.Contains(a[8..16])), TagAtoms(await File.ReadAllBytesAsync(path)).Where(a => !changed.Contains(a[8..16])));

        await Undo(path, snapshot);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    /// <summary>Free space takes up the change: the audio keeps its place.</summary>
    [SkippableTheory]
    [InlineData("free in meta")]
    [InlineData("free behind moov")]
    public async Task Write_WithFreeSpace_LeavesTheAudioInPlace(string layout)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, All[layout]);
        var before = await File.ReadAllBytesAsync(path);

        await Saved(path, Change(("title", new string('x', 2000))));

        var after = await File.ReadAllBytesAsync(path);
        Assert.Equal(before.Length, after.Length);
        Assert.Equal(ChunkOffsets(before), ChunkOffsets(after));
        Assert.Equal(Raw(before, "mdat"), Raw(after, "mdat"));
    }

    /// <summary>The atoms Coral adds are part of the tag, also for the check of the audio.</summary>
    [SkippableTheory]
    [InlineData("no udta")]
    [InlineData("no udta, audio first")]
    [InlineData("udta without meta")]
    [InlineData("empty udta that ends in a zero")]
    [InlineData("meta without ilst")]
    public async Task Write_AFileWithoutTags_GetsThem_AndUndoGivesTheSameBytes(string form)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(form.EndsWith("first") ? "first" : "last", Tagged: false));
        if (!form.StartsWith("no udta"))
        {
            await Rewrite(path, "moov", moov => [.. moov, .. form switch
            {
                "udta without meta" => Atom("udta", Atom("chpl", [1, 0, 0, 0, 0, 0, 0, 0, 0])),
                "meta without ilst" => Atom("udta", Atom("meta", new byte[4], Atom("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, .. new byte[12]]))),
                _ => Atom("udta", new byte[4]),
            }]);
        }
        var before = await File.ReadAllBytesAsync(path);
        var (snapshot, digest, audio) = (TagWriter.Snapshot(path)!, TagWriter.AudioDigest(path), AudioAt(before));
        Assert.Empty(TagWriter.Read(path)!.Tags);
        var blue = new FilePicture(3, "image/png", "", await Picture(_directory, "blue"));

        await Saved(path, new(new Dictionary<string, string?> { ["title"] = "Sun Song", ["track"] = "2", ["label"] = "Tide" }, new CoverChange(blue)));

        Assert.Equal(audio, AudioAt(await File.ReadAllBytesAsync(path)));
        Assert.Equal(digest, TagWriter.AudioDigest(path));
        var atl = AtlFile.Read(path);
        Assert.Equal(("Sun Song", 2), (atl.Title, atl.TrackNumber));
        Assert.Equal(blue.Data, Assert.Single(TagWriter.Read(path)!.Pictures).Data);
        Assert.Equal("Tide", ReleaseTags.Read(atl).Label);

        // A tag removed again, then the old bytes
        await Saved(path, Change(("title", null)));
        await Undo(path, snapshot);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    /// <summary>Changes the content of an atom of the top level, and moves the offsets that point behind it.</summary>
    private static async Task Rewrite(string path, string type, Func<byte[], byte[]> change)
    {
        var file = await File.ReadAllBytesAsync(path);
        var atom = AtomAt(file, type);
        var changed = Atom(type, change(file[(atom.Start + 8)..atom.End]));
        var by = changed.Length - (atom.End - atom.Start);
        byte[] result = [.. file[..atom.Start], .. changed, .. file[atom.End..]];
        TagFixtures.Offsets(result, (offset, _) => offset >= atom.End ? offset + by : offset);
        await File.WriteAllBytesAsync(path, result);
    }

    [SkippableTheory]
    [InlineData("last")]
    [InlineData("first")]
    public async Task Write_AWrongChunkOffsetInTheCopy_FailsTheCheck(string audio)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(audio));
        var before = await File.ReadAllBytesAsync(path);
        _writer.DamageCopy = copy =>
        {
            var file = File.ReadAllBytes(copy);
            TagFixtures.Offsets(file, (offset, i) => i == 1 ? offset + 1 : offset);
            File.WriteAllBytes(copy, file);
        };

        var result = await Write(path, Change(("title", "Sun Song")));

        Assert.Equal((TagWriteOutcome.CheckFailed, "the audio bytes differ"), (result.Outcome, result.Detail));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    // MARK: Tags

    [SkippableFact]
    public async Task Read_ShowsTags_AndKeepsOtherAppsDataApart()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(), [.. await Mp4Tags(_directory), AtomText("©wrt", "Composer"), Atom("tmpo", AtomData(21, [0, 0])), Atom("cpil", AtomData(21, [1])),
            AtomText("©grp", ""), Freeform("com.apple.iTunes", "ALBUMARTIST", "Moon Band"), AtomText("©mvn", "Movement")]);

        var tags = TagWriter.Read(path)!;

        Assert.Equal(new Dictionary<string, string>
        {
            ["title"] = "Moon Song", ["artist"] = "Moon Band feat. Star", ["album"] = "Orbits", ["album_artist"] = "Moon Band", ["date"] = "2021-05",
            ["genre"] = "Ambient", ["track"] = "3", ["tracktotal"] = "12", ["disc"] = "1", ["label"] = "Tide Records", ["----:com.example:mood"] = "calm",
            ["encoder"] = "Some Encoder 1.0", ["composer"] = "Composer", ["compilation"] = "1",
        }, tags.Tags.ToDictionary(t => t.Key, t => t.Value));
        Assert.Equal(["----:com.apple.iTunes:iTunSMPB", "----:com.serato.dj:markersv2", "pgap", "xyz1", "©mvn"], tags.AppData.Select(a => a.Name));
    }

    [SkippableFact]
    public async Task Write_TagsOfEveryKind_AreReadByOtherReaders()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(Tagged: false));
        (string, string)[] tags =
        [
            ("title", "Sun ✦"), ("artist", "A"), ("album", "B"), ("album_artist", "C"), ("date", "2021-05-14"), ("genre", "Dub"), ("label", "Tide"),
            ("catalognumber", "TIDE001"), ("track", "2"), ("tracktotal", "9"), ("disc", "1"), ("disctotal", "3"), ("initialkey", "8A"), ("bpm", "174"),
            ("isrc", "GBAAA2100001"), ("upc", "5054289467998"), ("compilation", "1"), ("comment", "Hi"), ("composer", "D"), ("mood", "calm"),
            ("----:com.example:energy", "high"),
        ];

        await Saved(path, Change(tags.Select(t => (t.Item1, (string?)t.Item2)).ToArray()));

        Assert.Equal(tags.OrderBy(t => t.Item1), TagWriter.Read(path)!.Tags.Select(t => (t.Key, t.Value)).OrderBy(t => t.Key));
        var atl = AtlFile.Read(path);
        Assert.Equal((2, 9, 1, 3), (atl.TrackNumber, atl.TrackTotal, atl.DiscNumber, atl.DiscTotal));
        Assert.Equal((174f, "D", "GBAAA2100001"), (atl.BPM, atl.Composer, ReleaseTags.Isrc(atl)));
        Assert.Equal("calm", atl.AdditionalFields["MOOD"]);
        Assert.Equal(new ReleaseTags("Tide", "TIDE001", "5054289467998", "2021-05-14"), ReleaseTags.Read(atl));
    }

    [SkippableTheory]
    [InlineData("track", "01", "1", "12")]
    [InlineData("track", "0", null, "12")]
    [InlineData("track", null, null, "12")]
    [InlineData("tracktotal", "012", "3", "12")]
    [InlineData("tracktotal", "0", "3", null)]
    [InlineData("tracktotal", null, "3", null)]
    public async Task Write_ANumber_KeepsTheOther(string key, string? value, string? track, string? total)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new());

        await Saved(path, Change((key, value)));

        var tags = TagWriter.Read(path)!;
        Assert.Equal((track, total, "1"), (tags["track"], tags["tracktotal"], tags["disc"]));
        var atl = AtlFile.Read(path);
        Assert.Equal((int.Parse(track ?? "0"), int.Parse(total ?? "0")), (atl.TrackNumber ?? 0, atl.TrackTotal ?? 0));
    }

    [SkippableTheory]
    [InlineData("0174")]
    [InlineData("174.0")]
    public async Task Write_Bpm_GoesIntoBothTagsOfIt(string bpm)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(), [Atom("tmpo", AtomData(21, [0, 120])), Freeform("com.apple.iTunes", "bpm", "120")]);

        await Saved(path, Change(("bpm", bpm)));

        Assert.Equal(new TagEntry("bpm", "174"), Assert.Single(TagWriter.Read(path)!.Tags));
        Assert.Equal([Convert.ToHexString(Atom("tmpo", AtomData(21, [0, 174]))), Convert.ToHexString(Freeform("com.apple.iTunes", "bpm", "174"))], TagAtoms(await File.ReadAllBytesAsync(path)));
    }

    [SkippableTheory]
    [InlineData("track", "A1", "M4A files can only hold a whole number as track number.")]
    [InlineData("tracktotal", "x", "M4A files can only hold a whole number as total tracks.")]
    [InlineData("disc", "1/2", "M4A files can only hold a whole number as disc number.")]
    [InlineData("disctotal", "-1", "M4A files can only hold a whole number as total discs.")]
    [InlineData("bpm", "174.5", "M4A files can only hold a whole number as BPM.")]
    [InlineData("compilation", "yes", "M4A files can only hold a whole number as compilation.")]
    [InlineData("track", "70000", "M4A files can only hold a number up to 65535 as track number.")]
    public async Task Write_AValueTheFileCantHold_SaysWhich(string key, string value, string line)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new());
        var before = await File.ReadAllBytesAsync(path);

        var result = await Write(path, Change(("title", "x"), (key, value)));

        Assert.Equal((TagWriteOutcome.ValueLeftOut, line), (result.Outcome, TagEditService.Reason(result)));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [SkippableTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Write_AGenreCode_GivesWayToTheName(bool alsoAName)
    {
        Ffmpeg.SkipUnlessInstalled();
        byte[][] code = [Atom("gnre", AtomData(0, [0, 18]))];
        var path = await Mp4(_directory, new(), alsoAName ? [.. code, AtomText("©gen", "Rock")] : code);
        Assert.Equal("Rock", TagWriter.Read(path)!["genre"]);
        await Saved(path, Change(("title", "x")));
        Assert.Contains(Convert.ToHexString(code[0]), TagAtoms(await File.ReadAllBytesAsync(path)));

        await Saved(path, Change(("title", null), ("genre", "Dub")));

        Assert.Equal([Convert.ToHexString(AtomText("©gen", "Dub"))], TagAtoms(await File.ReadAllBytesAsync(path)));
    }

    [SkippableFact]
    public async Task Write_SeveralValues_StayUntilTheTagIsEdited()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(), [AtomText("©ART", "One", "Two"), AtomText("©gen", "Dub"), AtomText("©gen", "Techno")]);
        var atoms = TagAtoms(await File.ReadAllBytesAsync(path));
        Assert.Equal([new("artist", "One; Two", 2), new("genre", "Dub; Techno", 2)], TagWriter.Read(path)!.Tags);

        await Saved(path, Change(("date", "2020")));
        Assert.Equal(atoms, TagAtoms(await File.ReadAllBytesAsync(path)).Take(3));

        // One of the old values alone is a change too
        await Saved(path, Change(("artist", "One"), ("genre", "Dub"), ("date", null)));
        Assert.Equal([Convert.ToHexString(AtomText("©ART", "One")), Convert.ToHexString(AtomText("©gen", "Dub"))], TagAtoms(await File.ReadAllBytesAsync(path)));
    }

    [SkippableFact]
    public async Task Write_ACover_TakesThePlaceOfEveryPicture()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (red, green, blue) = (await Picture(_directory, "red"), await Picture(_directory, "green"), await Picture(_directory, "blue"));
        var path = await Mp4(_directory, new(), [AtomText("©nam", "x"), Atom("covr", AtomData(14, red), Atom("name", new byte[4]), AtomData(0, green)), AtomText("©ART", "y")]);
        Assert.Equal([red, green], TagWriter.Read(path)!.Pictures.Select(p => p.Data));

        await Saved(path, new(new Dictionary<string, string?>(), new CoverChange(new FilePicture(3, "image/png", "", blue))));

        Assert.Equal(Convert.ToHexString(Atom("covr", AtomData(14, blue))), TagAtoms(await File.ReadAllBytesAsync(path))[1]);
        Assert.Equal(blue, AlbumArtworkSource.Picture(AtlFile.Read(path))!.PictureData);
        await Saved(path, new(new Dictionary<string, string?>(), new CoverChange(null)));
        Assert.Equal([Convert.ToHexString(AtomText("©nam", "x")), Convert.ToHexString(AtomText("©ART", "y"))], TagAtoms(await File.ReadAllBytesAsync(path)));
    }

    /// <summary>A title in UTF-16, which Coral doesn't read: it stays, and is never written a second time.</summary>
    [SkippableFact]
    public async Task Write_ATagCoralCantRead_IsRefusedOnlyWhenItWouldChange()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(), [Atom("©nam", AtomData(2, Encoding.BigEndianUnicode.GetBytes("Moon"))), AtomText("©gen", "Dub")]);

        Assert.Equal(TagWriteOutcome.FormatLeftOut, (await Write(path, Change(("title", "x")))).Outcome);
        await Saved(path, Change(("genre", "Techno")));
        Assert.Single(TagWriter.Read(path)!.AppData);
    }

    // MARK: Unusual files

    [SkippableTheory]
    [InlineData("an empty file")]
    [InlineData("cut in the audio")]
    [InlineData("cut in moov")]
    [InlineData("loose bytes at the end")]
    [InlineData("audio of size 0")]
    [InlineData("two moov")]
    [InlineData("no moov")]
    [InlineData("two ilst")]
    [InlineData("ilst in moov/meta")]
    [InlineData("ilst in the second udta")]
    [InlineData("tags of the type mdta")]
    [InlineData("meta without its version")]
    [InlineData("a tag longer than ilst")]
    [InlineData("a fragment")]
    [InlineData("mvex")]
    [InlineData("saio")]
    [InlineData("an offset outside the audio")]
    [InlineData("a wrong count of offsets")]
    [InlineData("protected audio")]
    [InlineData("audio in another file")]
    [InlineData("atoms nested too deep")]
    public async Task Write_AFormCoralDoesntWrite_IsRefusedAndStays(string form)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new(form == "cut in moov" ? "first" : "last", Tagged: !form.StartsWith("meta")));
        var file = await File.ReadAllBytesAsync(path);
        var moov = AtomAt(file, "moov");
        byte[] list = Atom("meta", new byte[4], Atom("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, .. new byte[9]]), Atom("ilst", AtomText("©nam", "Other")));
        switch (form)
        {
            case "an empty file": file = []; break;
            case "cut in the audio": file = file[..(AtomAt(file, "mdat").End - 50)]; break;
            case "cut in moov": file = file[..(moov.End - 50)]; break;
            case "loose bytes at the end": file = [.. file, 0, 0, 0]; break;
            case "audio of size 0": file = file[..AtomAt(file, "mdat").End]; new byte[4].CopyTo(file, AtomAt(file, "mdat").Start); break;
            case "two moov": file = [.. file, .. file[moov.Start..moov.End]]; break;
            case "no moov": "skip"u8.CopyTo(file.AsSpan(moov.Start + 4)); break;
            case "a fragment": file = [.. file, .. Atom("moof", new byte[8])]; break;
            case "a tag longer than ilst": file[AtomAt(file, "moov/udta/meta/ilst").Start + 8 + 2] = 0xFF; break;
            case "tags of the type mdta": "mdta"u8.CopyTo(file.AsSpan(AtomAt(file, "moov/udta/meta/hdlr").Start + 16)); break;
            case "an offset outside the audio": TagFixtures.Offsets(file, (o, i) => i == 0 ? 4 : o); break;
            case "a wrong count of offsets": BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(AtomAt(file, "moov/trak/mdia/minf/stbl/stco").Start + 12), -1); break;
            case "protected audio": "drms"u8.CopyTo(file.AsSpan(AtomAt(file, "moov/trak/mdia/minf/stbl/stsd").Start + 20)); break;
            case "audio in another file": file[AtomAt(file, "moov/trak/mdia/minf/dinf/dref").Start + 16 + 11] = 0; break;
            default:
                byte[] extra = form switch
                {
                    "two ilst" => Atom("udta", list),
                    "ilst in moov/meta" => list,
                    "ilst in the second udta" => Atom("udta", list),
                    "mvex" => Atom("mvex", new byte[8]),
                    "meta without its version" => Atom("udta", Atom("meta", Atom("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, .. new byte[9]]), Atom("ilst"))),
                    "saio" => Atom("trak", Atom("mdia", Atom("minf", Atom("stbl", Atom("saio", new byte[8]))))),
                    _ => Enumerable.Range(0, 30).Aggregate(Array.Empty<byte>(), (inner, _) => Atom("udta", inner)),
                };
                if (form == "ilst in the second udta")
                    "none"u8.CopyTo(file.AsSpan(AtomAt(file, "moov/udta/meta/ilst").Start + 4));
                await File.WriteAllBytesAsync(path, file);
                await Rewrite(path, "moov", m => [.. m, .. extra]);
                file = await File.ReadAllBytesAsync(path);
                break;
        }
        await File.WriteAllBytesAsync(path, file);

        var result = await Write(path, Change(("title", "x")));

        Assert.Equal(TagWriteOutcome.FormatLeftOut, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.Detail));
        Assert.Throws<UnsupportedTagFormatException>(() => TagWriter.Read(path));
        Assert.Equal(file, await File.ReadAllBytesAsync(path));
        Assert.Single(Directory.GetFiles(_directory));
    }

    /// <summary>A size of 1 says that the size is in the next 8 bytes.</summary>
    [SkippableTheory]
    [InlineData("size in 8 bytes")]
    [InlineData("ilst before hdlr")]
    public async Task Write_RareButWholeForms_AreWrittenAndUndone(string form)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Mp4(_directory, new());
        var file = await File.ReadAllBytesAsync(path);
        var audio = AtomAt(file, "mdat");
        if (form == "size in 8 bytes")
        {
            var size = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(size, audio.End - audio.Start + 8);
            TagFixtures.Offsets(file, (o, _) => o + 8);
            file = [.. file[..audio.Start], 0, 0, 0, 1, .. "mdat"u8, .. size, .. file[(audio.Start + 8)..]];
        }
        await File.WriteAllBytesAsync(path, file);
        if (form == "ilst before hdlr")
        {
            var meta = AtomAt(file, "moov/udta/meta");
            var parts = Atoms(file, meta.Start + 12, meta.End).Select(a => file[a.Start..a.End]).ToList();
            var udta = Atom("udta", Atom("meta", new byte[4], parts[1], parts[0]));
            var old = AtomAt(file, "moov/udta");
            var moov = AtomAt(file, "moov");
            await Rewrite(path, "moov", _ => [.. file[(moov.Start + 8)..old.Start], .. udta, .. file[old.End..moov.End]]);
        }
        var before = await File.ReadAllBytesAsync(path);
        var snapshot = TagWriter.Snapshot(path)!;

        await Saved(path, Change(("title", "Sun Song")));

        Assert.Equal("Sun Song", AtlFile.Read(path).Title);
        Assert.Equal(AudioAt(before), AudioAt(await File.ReadAllBytesAsync(path)));
        await Undo(path, snapshot);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }
}
