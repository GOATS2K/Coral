using System.Text;
using CliWrap;
using CliWrap.Buffered;
using Coral.Services.Indexer;
using Coral.Services.Tagging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Coral.Services.Tests.Tagging.TagFixtures;
using Chunk = Coral.Services.Tests.Tagging.TagFixtures.Chunk;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// WAV and AIFF files with the chunks real DJ libraries have: no old title stays anywhere, every other chunk stays byte
/// for byte and in order, Undo gives the same file back, and a file with a hidden or broken tag is never touched.
/// </summary>
public class ChunkFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"coral-chunks-{Guid.NewGuid():N}");
    private readonly TagWriter _writer = new(NullLogger<TagWriter>.Instance);

    public ChunkFileTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static Dictionary<string, string?> Changes(params (string Key, string? Value)[] changes) =>
        changes.ToDictionary(c => c.Key, c => c.Value);

    private string Save(bool aiff, byte[] file)
    {
        var path = Path.Combine(_directory, aiff ? "a.aiff" : "a.wav");
        File.WriteAllBytes(path, file);
        return path;
    }

    private Task<TagWriteResult> Write(string path, TagChanges changes) => _writer.WriteAsync(path, changes, null, CancellationToken.None);

    private async Task<List<Chunk>> Written(string path, params (string Key, string? Value)[] changes)
    {
        var result = await Write(path, new TagChanges(Changes(changes)));
        Assert.True(result.Ok, $"{result.Outcome} {result.Detail}");
        return ChunksOf(await File.ReadAllBytesAsync(path));
    }

    private static async Task<string> Ffprobe(string path) =>
        (await Cli.Wrap("ffprobe").WithArguments(["-v", "error", "-show_entries", "format_tags", "-of", "default=nw=1", path]).ExecuteBufferedAsync()).StandardOutput;

    private static FileTags Tag(Chunk chunk) => new Mp3File().Read(new MemoryStream(chunk.Data));

    private static bool IsTag(Chunk chunk) =>
        chunk.Id is "ID3 " or "id3 " or "NAME" or "AUTH" or "ANNO" || (chunk.Id == "LIST" && Encoding.ASCII.GetString(chunk.Data, 0, 4) == "INFO");

    private static string Hex(Chunk chunk) => $"{chunk.Id}{Convert.ToHexString(chunk.Data)}";

    private static Dictionary<string, string> InfoOf(Chunk list) =>
        ChunksOf([.. new byte[12], .. list.Data[4..]]).ToDictionary(c => c.Id, c => Encoding.UTF8.GetString(c.Data).TrimEnd('\0'));

    /// <summary>The chunks of other apps found in real files, with odd sizes too.</summary>
    private static Chunk[] OthersOf(params string[] ids) =>
        ids.Select((id, i) => new Chunk(id, id switch
        {
            // ATL reads into these, so they are whole: one cue point, no loops, an empty description
            "cue " => [1, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, .. "data"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0],
            "smpl" => [.. new byte[12], 60, .. new byte[23]],
            "bext" => [.. "A recording"u8, .. new byte[592]],
            "COMT" => [0, 1, 0, 0, 0, 0, 0, 1, 0, 4, .. "Take"u8],
            "iXML" => "<BWFXML><PROJECT>Set</PROJECT></BWFXML>"u8.ToArray(),
            _ => Enumerable.Range(1, 21 + i).Select(n => (byte)(n * 7 + i)).ToArray(),
        })).ToArray();

    private static readonly Chunk Adtl = new("LIST", [.. "adtl"u8, .. ChunkBytes(false, new Chunk("labl", [1, 0, 0, 0, .. "Old Title"u8, 0]))]);

    private async Task<byte[]> Layout(string name)
    {
        var aiff = name.StartsWith("aif");
        var audio = await Audio(_directory, aiff, name.Contains("24") ? 24 : 16, name == "aifc" ? "pcm_s16le" : null);
        var info = Info(("INAM", "Old Title"), ("IART", "Old Artist"), ("ISFT", "Some App 1"), ("IPRT", "3/12"));
        var id3 = SmallId3(("TIT2", "Old Title"), ("TPE1", "Old Artist"));
        return name switch
        {
            "wav-all-24" => ChunkFile(false,
            [
                .. OthersOf("JUNK", "bext", "minf", "elm1", "regn", "umid"), audio[0], .. OthersOf("pad "), info, audio[1],
                .. OthersOf("smpl", "cue ", "acid", "iXML", "LGWV", "ResU", "DGDA", "sav1", "sav2"), Adtl, new("id3 ", id3),
            ]),
            "wav-two-id3-v4" => ChunkFile(false, [.. audio, info, new("ID3 ", await Id3(_directory, 4)), .. OthersOf("LGWV"), new("id3 ", id3)]),
            "wav-two-id3-v3" => ChunkFile(false, [.. audio, new("ID3 ", await Id3(_directory, 3)), new("id3 ", await Id3(_directory, 3))]),
            "wav-id3-first" => ChunkFile(false, [audio[0], new("id3 ", id3), audio[1], info]),
            "wav-info-only" => ChunkFile(false, [audio[0], info, audio[1]]),
            "wav-bare-24" => ChunkFile(false, audio),
            // COMM, SSND, then a tag without padding and the pad byte counted in the chunk's size
            "aiff-shop" => ChunkFile(true, [.. audio, new("ID3 ", [.. LargeId3("Old Title", 301_553), 0])]),
            "wav-pad-counted" => ChunkFile(false, [.. audio, new("id3 ", [.. LargeId3("Old Title", 1_001), 0])]),
            "aiff-name" => ChunkFile(true, [new("NAME", "Old Title"u8.ToArray()), .. OthersOf("COMT", "MARK"), .. audio, new("AUTH", "Old Artist"u8.ToArray())]),
            "aiff-name-last-24" => ChunkFile(true, [.. audio, new("ID3 ", id3), new("NAME", "Old Title"u8.ToArray()), .. OthersOf("(c) ")]),
            "aiff-bare" => ChunkFile(true, audio),
            "aifc" => ChunkFile(true, [.. audio, new("ID3 ", id3)], type: "AIFC"),
            // Broken files that play
            "wav-size-too-small" => ChunkFile(false, [.. audio, info, new("id3 ", id3)], wrongBy: -60),
            "wav-size-too-large" => ChunkFile(false, [.. audio, info, new("id3 ", id3)], wrongBy: 2_000),
            "wav-size-stops-before-tag" => ChunkFile(false, [.. audio, new("id3 ", id3)], wrongBy: -id3.Length - 8),
            "aiff-size-too-large" => ChunkFile(true, [.. audio, new("ID3 ", id3)], wrongBy: 500),
            "wav-zeros-at-the-end" => [.. ChunkFile(false, [.. audio, new("id3 ", id3)]), .. new byte[37]],
            "wav-zeros-after-the-tag" => ChunkFile(false, [.. audio, new("id3 ", [.. id3, .. new byte[50]])]),
            "wav-bytes-after-the-tag" => ChunkFile(false, [.. audio, new("id3 ", [.. id3, 1, 2, 3])]),
            "wav-tag-longer-than-chunk" => ChunkFile(false, [.. audio, new("id3 ", [.. id3[..9], (byte)(id3[9] + 10), .. id3[10..]])]),
            "wav-no-last-pad" => ChunkFile(false, [.. audio, info, new("id3 ", [.. id3, .. new byte[1 - id3.Length % 2]], Pad: false)]),
            _ => throw new ArgumentException(name),
        };
    }

    [SkippableTheory]
    [InlineData("wav-all-24")]
    [InlineData("wav-two-id3-v4")]
    [InlineData("wav-two-id3-v3")]
    [InlineData("wav-id3-first")]
    [InlineData("wav-info-only")]
    [InlineData("wav-bare-24")]
    [InlineData("aiff-shop")]
    [InlineData("wav-pad-counted")]
    [InlineData("aiff-name")]
    [InlineData("aiff-name-last-24")]
    [InlineData("aiff-bare")]
    [InlineData("aifc")]
    [InlineData("wav-size-too-small")]
    [InlineData("wav-size-too-large")]
    [InlineData("wav-size-stops-before-tag")]
    [InlineData("aiff-size-too-large")]
    [InlineData("wav-zeros-at-the-end")]
    [InlineData("wav-zeros-after-the-tag")]
    [InlineData("wav-bytes-after-the-tag")]
    [InlineData("wav-tag-longer-than-chunk")]
    [InlineData("wav-no-last-pad")]
    public async Task Write_KeepsEveryOtherChunk_LeavesNoOldTitle_AndUndoes(string layout)
    {
        Ffmpeg.SkipUnlessInstalled();
        var original = await Layout(layout);
        var path = Save(layout.StartsWith("aif"), original);
        var hash = await new FfmpegAudioHash().HashAsync(path, CancellationToken.None);
        var snapshot = TagWriter.Snapshot(path)!;
        var cover = new FilePicture(3, "image/png", "", await Picture(_directory, "blue"), 8, 8);

        var result = await Write(path, new TagChanges(Changes(("title", "Søn ✦"), ("artist", "New Artist")), new CoverChange(cover)));

        Assert.True(result.Ok, $"{result.Outcome} {result.Detail}");
        var file = await File.ReadAllBytesAsync(path);
        var chunks = ChunksOf(file);
        var riff = file[0] == 'F' ? file[4] << 24 | file[5] << 16 | file[6] << 8 | file[7] : BitConverter.ToInt32(file, 4);
        Assert.Equal(file.Length - (layout == "wav-zeros-at-the-end" ? 37 : 0), riff + 8);
        Assert.Equal(ChunksOf(original).Where(c => !IsTag(c)).Select(Hex), chunks.Where(c => !IsTag(c)).Select(Hex));
        Assert.Equal(hash, await new FfmpegAudioHash().HashAsync(path, CancellationToken.None));

        // Every place that holds tags has the new ones
        Assert.All(chunks.Where(c => c.Id is "ID3 " or "id3 "), c =>
        {
            Assert.Equal("Søn ✦", Tag(c)["title"]);
            Assert.Equal("New Artist", Tag(c)["artist"]);
            Assert.Equal(cover.Data, CoverPlace.In(Tag(c).Pictures)!.Data);
        });
        Assert.All(chunks.Where(c => c.Id == "NAME"), c => Assert.Equal("Søn ✦", Encoding.UTF8.GetString(c.Data)));
        if (!layout.StartsWith("aif"))
        {
            var info = InfoOf(Assert.Single(chunks, c => c.Id == "LIST" && IsTag(c)));
            Assert.Equal("Søn ✦", info["INAM"]);
            Assert.Equal("New Artist", info["IART"]);
        }
        var probe = await Ffprobe(path);
        Assert.Contains("Søn ✦", probe);
        Assert.DoesNotContain("Old", probe);
        Assert.DoesNotContain("Moon", probe.Split('\n').FirstOrDefault(l => l.Contains(":title=")) ?? "");
        Assert.Equal("Søn ✦", AtlFile.Read(path).Title);

        var copy = TagWriter.CopyNameFor(path);
        var undone = await _writer.RestoreCopyAsync(path, copy, snapshot, null, CancellationToken.None);
        Assert.True(undone.Ok, $"{undone.Outcome} {undone.Detail}");
        Assert.Equal(original, await File.ReadAllBytesAsync(copy));
    }

    /// <summary>An odd last chunk without its pad byte gets it, and the tag stands behind it.</summary>
    [SkippableFact]
    public async Task Write_AnOddLastChunkWithoutItsPadByte_GetsIt()
    {
        Ffmpeg.SkipUnlessInstalled();
        var odd = new Chunk("acid", [1, 2, 3], Pad: false);
        var path = Save(false, ChunkFile(false, [.. await Audio(_directory, false), odd]));

        var chunks = await Written(path, ("title", "New"));

        Assert.Equal(["fmt ", "data", "acid", "LIST", "id3 "], chunks.Select(c => c.Id));
        Assert.Equal(odd.Data, chunks[2].Data);
    }

    /// <summary>With two ID3 chunks a save of only the genre also corrects the older one's title; each keeps its own data.</summary>
    [SkippableFact]
    public async Task Write_TwoId3Chunks_BothGetTheTitleCoralShows()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = Save(false, ChunkFile(false, [.. await Audio(_directory, false), new("ID3 ", await Id3(_directory, 4)), new("id3 ", SmallId3(("TIT2", "Right")))]));
        var before = TagWriter.Read(path)!;
        Assert.Equal("Right", before["title"]);
        Assert.Equal("Orbits", before["album"]); // only the older one has it

        var id3 = (await Written(path, ("genre", "Dub"))).Where(c => c.Id is "ID3 " or "id3 ").Select(Tag).ToList();

        Assert.Equal(["Right", "Right"], id3.Select(t => t["title"]));
        Assert.Equal(["Dub", "Dub"], id3.Select(t => t["genre"]));
        Assert.Equal("Orbits", id3[1]["album"]);
        Assert.Contains(id3[0].AppData, a => a.Name == "GEOB");
        Assert.NotEmpty(id3[0].Pictures);
        Assert.Contains(before.AppData, a => a.Name == "GEOB");
    }

    /// <summary>A new tag starts with every tag the file has, so an app that reads only that one shows them.</summary>
    [SkippableTheory]
    [InlineData("wav-info-only")]
    [InlineData("aiff-name")]
    public async Task Write_OnlyTheGenre_ANewId3TagHasTheOldTags(string layout)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = Save(layout.StartsWith("aif"), await Layout(layout));

        var tag = Tag((await Written(path, ("genre", "Dub")))[^1]);

        Assert.Equal("Dub", tag["genre"]);
        Assert.Equal("Old Title", tag["title"]);
        Assert.Equal("Old Artist", tag["artist"]);
        if (layout == "wav-info-only")
            Assert.Equal("3/12", $"{tag["track"]}/{tag["tracktotal"]}");
    }

    [SkippableFact]
    public async Task Write_OnlyTheGenre_Id3AndInfoFillEachOther()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = Save(false, ChunkFile(false,
            [.. await Audio(_directory, false), Info(("INAM", "Title"), ("IPRD", "Wrong")), new("id3 ", SmallId3(("TALB", "Album"), ("TPE1", "Artist"), ("TIT2", "")))]));

        var chunks = await Written(path, ("genre", "Dub"));

        Assert.Equal("Title", Tag(chunks[^1])["title"]);
        Assert.Equal(new Dictionary<string, string> { ["INAM"] = "Title", ["IPRD"] = "Album", ["IART"] = "Artist", ["IGNR"] = "Dub" }, InfoOf(chunks[2]));
    }

    /// <summary>ATL reads ANNO as the comment, so it changes and goes with it.</summary>
    [SkippableFact]
    public async Task Write_TheCommentOfAnAiff_IsAlsoItsAnnotation()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = Save(true, ChunkFile(true, [.. await Audio(_directory, true), new("ANNO", "Old one"u8.ToArray()), new("ANNO", "Old two"u8.ToArray())]));
        Assert.StartsWith("Old one", AtlFile.Read(path).Comment);
        Assert.Equal("Old one; Old two", TagWriter.Read(path)!["comment"]);

        // Another tag leaves both as they are
        Assert.Equal(2, (await Written(path, ("title", "New"))).Count(c => c.Id == "ANNO"));

        var chunks = await Written(path, ("comment", "New comment"));
        Assert.Equal("New comment", Encoding.UTF8.GetString(Assert.Single(chunks, c => c.Id == "ANNO").Data));
        Assert.Equal("New comment", AtlFile.Read(path).Comment);

        Assert.DoesNotContain(await Written(path, ("comment", null)), c => c.Id == "ANNO");
        Assert.Equal("", AtlFile.Read(path).Comment);
        Assert.Null(TagWriter.Read(path)!["comment"]);
    }

    [SkippableFact]
    public async Task Write_AFullDateInInfo_StaysWhenId3HasOnlyItsYear()
    {
        Ffmpeg.SkipUnlessInstalled();
        var audio = await Audio(_directory, false);
        async Task<string> DateAfter(string year, params (string, string?)[] changes)
        {
            var path = Save(false, ChunkFile(false, [.. audio, Info(("ICRD", "2021-05-14")), new("id3 ", SmallId3(("TYER", year)))]));
            return InfoOf((await Written(path, changes))[2]).GetValueOrDefault("ICRD", "");
        }

        Assert.Equal("2021-05-14", await DateAfter("2021", ("title", "New")));
        Assert.Equal("2020", await DateAfter("2020", ("title", "New")));
        Assert.Equal("2021", await DateAfter("2021", ("date", "2021")));
        Assert.Equal("", await DateAfter("2021", ("date", null)));
    }

    /// <summary>
    /// ID3 stores some genres as a code, which INFO has no place for: a save of another tag never puts the code there,
    /// and keeps the name INFO has. The older ID3 chunk keeps its name too.
    /// </summary>
    [SkippableTheory]
    [InlineData("(17)", "Rock", "Rock")]
    [InlineData("(17)", null, "Rock")]
    [InlineData("(17)Rock", "Rock", "Rock")]
    [InlineData("(17)Rock", null, "Rock")]
    [InlineData("17", null, "Rock")]
    [InlineData("(17)(26)Late Night", null, "Rock; Ambient; Late Night")]
    [InlineData("(999)", null, "(999)")]
    [InlineData("Bass (UK)", null, "Bass (UK)")]
    [InlineData("(UK) Bass", null, "(UK) Bass")]
    [InlineData("(17)", "Pop", "Rock")]
    public async Task Write_AnotherTag_PutsTheNameOfAGenreCodeInInfo(string id3Genre, string? infoGenre, string expected)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = Save(false, ChunkFile(false,
        [
            .. await Audio(_directory, false), infoGenre == null ? Info(("INAM", "Old")) : Info(("INAM", "Old"), ("IGNR", infoGenre)),
            new("ID3 ", SmallId3(("TIT2", "Old"), ("TCON", expected))), new("id3 ", SmallId3(("TIT2", "Old"), ("TCON", id3Genre))),
        ]));

        var chunks = await Written(path, ("title", "New"));

        Assert.Equal(expected, InfoOf(chunks[2])["IGNR"]);
        Assert.Equal(expected, Tag(chunks[3])["genre"]);
        Assert.Equal(id3Genre, Tag(chunks[4])["genre"]); // not edited, so it stays as stored
        if (id3Genre.StartsWith("(17)") && !id3Genre.Contains("Late"))
            Assert.Equal("Rock", AtlFile.Read(path).Genre);
    }

    /// <summary>INFO as programs write it that leave out the pad byte after an odd entry.</summary>
    [SkippableFact]
    public async Task Write_AnOddInfoEntryWithoutItsPadByte_IsReadRight()
    {
        Ffmpeg.SkipUnlessInstalled();
        var list = new Chunk("LIST", [.. "INFO"u8, .. ChunkBytes(false,
            new Chunk("INAM", "Old"u8.ToArray(), Pad: false), new Chunk("ISFT", "App"u8.ToArray()), new Chunk("IART", "Artis"u8.ToArray(), Pad: false))]);
        var path = Save(false, ChunkFile(false, [.. await Audio(_directory, false), list]));
        Assert.Equal("Old", TagWriter.Read(path)!["title"]);
        Assert.Equal("Artis", TagWriter.Read(path)!["artist"]);

        var info = InfoOf((await Written(path, ("title", "New")))[2]);

        Assert.Equal(new Dictionary<string, string> { ["INAM"] = "New", ["ISFT"] = "App", ["IART"] = "Artis" }, info);
    }

    [SkippableTheory]
    [InlineData("hidden, size 4 too small")]
    [InlineData("hidden, size 4 too large")]
    [InlineData("hidden, padding")]
    [InlineData("junk at the end")]
    [InlineData("cut")]
    [InlineData("frame longer than its chunk")]
    [InlineData("two tags in one chunk")]
    [InlineData("info entry too long")]
    [InlineData("info entry with a broken name")]
    [InlineData("no audio")]
    [InlineData("size that ends before the audio")]
    [InlineData("two audio chunks")]
    [InlineData("RF64")]
    [InlineData("RIFX")]
    [InlineData("tag before RIFF")]
    [InlineData("too short")]
    [InlineData("empty")]
    public async Task Write_AFileThatIsNotWhole_IsRefusedAndStays(string kind)
    {
        Ffmpeg.SkipUnlessInstalled();
        var audio = await Audio(_directory, false);
        var tag = new Chunk("id3 ", SmallId3(("TIT2", "Hidden")));
        var whole = ChunkFile(false, [.. audio, tag]);
        // An app's chunk whose size is off, and the whole tag behind it
        byte[] Off(int by)
        {
            var file = ChunkFile(false, [.. audio, new("LGWV", Enumerable.Repeat((byte)200, 40).ToArray()), tag]);
            file[file.Length - 8 - tag.Data.Length - (tag.Data.Length & 1) - 44] += (byte)by;
            return file;
        }
        var file = kind switch
        {
            "hidden, size 4 too small" => Off(-4),
            "hidden, size 4 too large" => Off(4),
            "hidden, padding" => [.. ChunkFile(false, audio), .. new byte[6], .. ChunkBytes(false, tag)],
            "junk at the end" => [.. whole, 0, 0, 9],
            "cut" => whole[..(whole.Length / 2)],
            "frame longer than its chunk" => ChunkFile(false, [.. audio, new("id3 ", tag.Data[..^3])]),
            "two tags in one chunk" => ChunkFile(false, [.. audio, new("id3 ", [.. tag.Data, .. tag.Data])]),
            "info entry too long" => ChunkFile(false, [.. audio, new("LIST", [.. "INFOINAM"u8, 90, 0, 0, 0, .. "Old"u8, 0])]),
            "info entry with a broken name" => ChunkFile(false, [.. audio, new("LIST", [.. Info(("INAM", "Old")).Data, 1, 2, 3, 4, 0, 0, 0, 0])]),
            "size that ends before the audio" => ChunkFile(false, [.. audio, tag], wrongBy: 16 - whole.Length),
            "no audio" => ChunkFile(false, [audio[0], tag]),
            "two audio chunks" => ChunkFile(false, [.. audio, audio[1], tag]),
            "RF64" => [.. "RF64"u8, .. whole[4..]],
            "RIFX" => [.. "RIFX"u8, .. whole[4..]],
            "tag before RIFF" => [.. tag.Data, .. whole],
            "too short" => whole[..9],
            "empty" => [],
            _ => throw new ArgumentException(kind),
        };
        var path = Save(false, file);

        var result = await Write(path, new TagChanges(Changes(("title", "New"))));

        Assert.Equal(TagWriteOutcome.FormatLeftOut, result.Outcome);
        Assert.False(string.IsNullOrEmpty(result.Detail));
        Assert.Equal(file, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.EnumerateFiles(_directory, "*" + TagWriter.TempSuffix));
    }
}
