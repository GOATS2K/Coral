using System.Text;
using System.Text.RegularExpressions;
using CliWrap;
using CliWrap.Buffered;
using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Encoders;
using Coral.Services.Converting;
using Coral.Services.Delivery;
using Coral.Services.Helpers;
using Coral.Services.Tagging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>Convert's files, made from scanned tracks and read back with ffprobe and byte by byte.</summary>
public partial class TagEditServiceTests
{
    private static readonly ConvertOptionsDto V0 = new() { Format = ConvertFormat.Mp3, Vbr = 0 };

    private readonly List<TranscoderService> _transcoders = [];

    /// <summary>Each test's own folder for what Coral makes.</summary>
    private readonly ServerConfiguration _config = new()
    {
        Paths = new PathSettings { Data = Path.Combine(ApplicationConfiguration.AppData, $"convert-{Guid.NewGuid():N}") },
    };

    private ConvertService Converting(TagEditService tags)
    {
        var transcoder = new TranscoderService(new EncoderFactory(), NullLogger<TranscoderService>.Instance, Options.Create(_config), 2);
        _transcoders.Add(transcoder);
        var delivery = new TrackDeliveryService(TestDatabase.Context, transcoder, Substitute.For<IFavoritedMappingHelper>(), new SyncJobStore());
        return new ConvertService(TestDatabase.Context, tags, delivery, transcoder, new ArtworkService(TestDatabase.Context, NullLogger<ArtworkService>.Instance),
            Options.Create(_config), NullLogger<ConvertService>.Instance);
    }

    private sealed record Loose(ConvertService Convert, string Path, Guid Id);

    /// <summary>The library with one more folder, and the only file in it.</summary>
    private async Task<Loose> StartWith(Func<string, Task<string>> make)
    {
        var path = "";
        var tags = await Start(async _ =>
        {
            var folder = Path.Combine(_root, "Loose");
            Directory.CreateDirectory(folder);
            path = await make(folder);
        });
        var id = (await TestDatabase.Context.Tracks.AsNoTracking().SingleAsync(t => t.AudioFile.FilePath == path)).Id;
        return new Loose(Converting(tags), path, id);
    }

    private static async Task Run(string program, params string[] args) =>
        await Cli.Wrap(program).WithArguments(args).ExecuteAsync();

    private static async Task<string> Flac(string folder, Dictionary<string, string> tags, int rate = 44100, int bits = 16)
    {
        var path = Path.Combine(folder, "a.flac");
        await Run("ffmpeg", ["-v", "error", "-f", "lavfi", "-i", $"sine=440:r={rate}:d=2", "-c:a", "flac", .. bits == 24 ? new[] { "-sample_fmt", "s32", "-bits_per_raw_sample", "24" } : ["-sample_fmt", "s16"],
            .. tags.SelectMany(t => new[] { "-metadata", $"{t.Key}={t.Value}" }), path]);
        return path;
    }

    private static async Task<string> Probe(string path, string entries) =>
        (await Cli.Wrap("ffprobe").WithArguments(["-v", "error", "-select_streams", "a", "-show_entries", entries, "-of", "default=nw=1", path]).ExecuteBufferedAsync()).StandardOutput;

    /// <summary>The frames of the ID3 tag at the start of a file: their names, a TXXX with its description.</summary>
    private static List<string> Frames(byte[] file)
    {
        var frames = new List<string>();
        for (var at = 10; at + 10 < file.Length && file[at] is >= (byte)'A' and <= (byte)'Z';)
        {
            var id = Encoding.ASCII.GetString(file, at, 4);
            var size = file[3] == 4 ? file[at + 4] << 21 | file[at + 5] << 14 | file[at + 6] << 7 | file[at + 7] : file[at + 4] << 24 | file[at + 5] << 16 | file[at + 6] << 8 | file[at + 7];
            frames.Add(id == "TXXX" ? $"TXXX:{Encoding.UTF8.GetString(file, at + 11, Array.IndexOf(file, (byte)0, at + 11) - at - 11)}" : id);
            at += 10 + size;
        }
        return frames;
    }

    private void NoConversionsLeft() =>
        Assert.Empty(Directory.Exists(_config.Paths.TranscodeDirectory) ? Directory.GetFiles(_config.Paths.TranscodeDirectory, "convert-*") : []);

    /// <summary>Makes the file and keeps its bytes. Coral's own copy is deleted, as after a send; the source never changes.</summary>
    private async Task<string> Converted(ConvertService convert, Guid id, string source, ConvertOptionsDto options)
    {
        var before = await File.ReadAllBytesAsync(source);
        var file = await convert.Make(id, options, CancellationToken.None);
        Assert.NotNull(file);
        Assert.Equal(before, await File.ReadAllBytesAsync(source));
        var kept = Path.Combine(Path.GetTempPath(), $"coral-converted-{Guid.NewGuid():N}{Path.GetExtension(file.Path)}");
        File.Copy(file.Path, kept);
        if (file.Temporary)
            File.Delete(file.Path);
        NoConversionsLeft();
        return kept;
    }

    private static readonly Dictionary<string, string> Shared = new()
    {
        ["composer"] = "Cø", ["remixer"] = "Re", ["lyricist"] = "Ly", ["conductor"] = "Con", ["copyright"] = "© 2026", ["lyrics"] = "One\nTwo 歌",
        ["grouping"] = "Gr", ["subtitle"] = "Su", ["originalartist"] = "Oa", ["originaldate"] = "1999", ["encodedby"] = "Me", ["media"] = "Vinyl",
        ["language"] = "eng", ["mood"] = "calm", ["titlesort"] = "Ts", ["artistsort"] = "As", ["albumsort"] = "Bs", ["albumartistsort"] = "Cs",
        ["something own"] = "kept",
    };

    [SkippableFact]
    public async Task Convert_AFlacToTheUsersMp3_HasEveryTagWhereAPlayerLooks()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(f => Flac(f, new(Shared)
        {
            ["title"] = "Tide", ["artist"] = "Moon Band", ["album"] = "Low", ["date"] = "2026-01-02", ["track"] = "1", ["PUBLISHER"] = "Tide Records",
            ["CATALOGNUMBER"] = "T1", ["ISRC"] = "GBAAA2600001", ["UPC"] = "5054289467998", ["SERATO_MARKERS_V2"] = TagFixtures.SeratoValue, ["encoder"] = "old",
        }));

        var mp3 = await Converted(convert, id, path, V0);

        var bytes = await File.ReadAllBytesAsync(mp3);
        Assert.Equal("ID3\u0003"u8.ToArray(), bytes[..4]);
        var frames = Frames(bytes);
        foreach (var frame in new[] { "TIT2", "TPE1", "TALB", "TYER", "TRCK", "TPUB", "TSRC", "TCOM", "TPE4", "TEXT", "TPE3", "TCOP", "USLT", "TIT1", "TIT3", "TOPE", "TORY",
                     "TENC", "TMED", "TLAN", "TSOT", "TSOP", "TSOA", "TSO2", "TXXX:MOOD", "TXXX:CATALOGNUMBER", "TXXX:UPC", "TXXX:SERATO_MARKERS_V2", "TXXX:SOMETHING OWN" })
            Assert.Contains(frame, frames);
        Assert.Equal(4, frames.Count(f => f.StartsWith("TXXX")) - 1);
        var seen = await Probe(mp3, "stream=codec_name:format=duration:format_tags");
        Assert.Contains("codec_name=mp3", seen);
        Assert.Contains("TAG:publisher=Tide Records", seen);
        Assert.Contains("TAG:composer=Cø", seen);
        Assert.Equal(2, double.Parse(Regex.Match(seen, @"duration=([\d.]+)").Groups[1].Value), 0.1);
    }

    [SkippableFact]
    public async Task Convert_AWavPack_WhoseTagsCoralOnlyReads_TakesThemAlong()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(async f =>
        {
            var file = Path.Combine(f, "a.wv");
            await Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "sine=d=2", "-c:a", "wavpack", "-metadata", "title=Tide", "-metadata", "composer=Co",
                "-metadata", "copyright=C", "-metadata", "mood=calm", file);
            return file;
        });

        var tags = TagWriter.Read(await Converted(convert, id, path, V0))!;

        Assert.Equal(("Tide", "Co", "C", "calm"), (tags["title"], tags["tcom"], tags["tcop"], tags["mood"]));
    }

    public static TheoryData<ConvertFormat, int> SharedTargets => new()
        { { ConvertFormat.Mp3, 3 }, { ConvertFormat.Mp3, 4 }, { ConvertFormat.Aiff, 3 }, { ConvertFormat.Aiff, 4 }, { ConvertFormat.Wav, 3 }, { ConvertFormat.Alac, 3 } };

    [SkippableTheory]
    [MemberData(nameof(SharedTargets))]
    public async Task Convert_TheSharedTags_GoThereAndBack(ConvertFormat format, int id3)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(f => Flac(f, new(Shared) { ["title"] = "Tide" }));
        var there = await Converted(convert, id, path, V0 with { Format = format, Id3 = id3 });
        // The same track, now this file
        var second = Path.Combine(_root, "Loose", "b" + Path.GetExtension(there));
        File.Move(there, second);
        await Scan();
        id = (await TestDatabase.Context.Tracks.AsNoTracking().SingleAsync(t => t.AudioFile.FilePath == second)).Id;

        var back = await Converted(Converting(Service()), id, second, new() { Format = ConvertFormat.Flac, CopyLossy = false });

        var tags = TagWriter.Read(back)!;
        foreach (var (key, value) in Shared)
            Assert.Equal((key, value), (key, tags[key]));
        Assert.All(tags.Tags, t => Assert.Contains(t.Key, Shared.Keys.Append("title").Append("encoder")));
    }

    [SkippableTheory]
    [InlineData("PUBLISHER", null, null, "P")]
    [InlineData(null, "ORGANIZATION", null, "O")]
    [InlineData("PUBLISHER", "ORGANIZATION", null, "O")]
    [InlineData("PUBLISHER", "ORGANIZATION", "LABEL", "L")]
    public async Task Convert_TheLabel_IsTheOneTheScanReads(string? publisher, string? organization, string? label, string expected)
    {
        Ffmpeg.SkipUnlessInstalled();
        var given = new[] { publisher, organization, label }.OfType<string>().ToDictionary(n => n, n => n[..1]);
        var (convert, path, id) = await StartWith(f => Flac(f, new(given) { ["title"] = "Tide" }));

        var mp3 = await Converted(convert, id, path, V0);

        Assert.Equal(expected, TagWriter.Read(mp3)!["label"]);
        Assert.Equal(expected, Assert.Single(await convert.Tracks(new([id]), CancellationToken.None)).Tags["label"]);
        Assert.Equal(given.Count - 1, Frames(await File.ReadAllBytesAsync(mp3)).Count(f => f is "TXXX:PUBLISHER" or "TXXX:ORGANIZATION"));
    }

    public static TheoryData<int, int> Sources => new() { { 44100, 16 }, { 48000, 24 }, { 88200, 24 }, { 96000, 24 } };

    [SkippableTheory]
    [MemberData(nameof(Sources))]
    public async Task Convert_EveryFormat_HasItsCodecRateAndDepth(int rate, int bits)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(f => Flac(f, new() { ["title"] = "Tide" }, rate, bits));
        foreach (var (format, codec) in new[]
                 {
                     (ConvertFormat.Mp3, "mp3"), (ConvertFormat.Aiff, $"pcm_s{bits}be"), (ConvertFormat.Wav, $"pcm_s{bits}le"), (ConvertFormat.Flac, "flac"),
                     (ConvertFormat.Alac, "alac"), (ConvertFormat.Aac, "aac"),
                 })
        {
            var made = await Converted(convert, id, path, new() { Format = format, Vbr = format == ConvertFormat.Mp3 ? 0 : null, Bitrate = format == ConvertFormat.Aac ? 256 : null });

            var seen = await Probe(made, "stream=codec_name,sample_rate,bits_per_raw_sample,bits_per_sample");
            Assert.Contains($"codec_name={codec}\n", seen.ReplaceLineEndings("\n"));
            var expected = format switch
            {
                ConvertFormat.Mp3 => Math.Min(rate, 48000),
                ConvertFormat.Aac => rate == 88200 ? 44100 : Math.Min(rate, 48000),
                _ => rate,
            };
            Assert.Contains($"sample_rate={expected}\n", seen.ReplaceLineEndings("\n"));
            if (format is ConvertFormat.Flac or ConvertFormat.Alac)
                Assert.Contains($"bits_per_raw_sample={bits}\n", seen.ReplaceLineEndings("\n"));
            Assert.Equal("Tide", TagWriter.Read(made)!["title"]);
        }
        var chosen = await Converted(convert, id, path, new() { Format = ConvertFormat.Flac, Bits = bits == 16 ? 24 : 16 });
        Assert.Contains($"bits_per_raw_sample={(bits == 16 ? 24 : 16)}", await Probe(chosen, "stream=bits_per_raw_sample"));
    }

    [SkippableTheory]
    [InlineData("a.m4a", 24, "-c:a", "alac", "-sample_fmt", "s32p", "-bits_per_raw_sample", "24")]
    [InlineData("a.m4a", 16, "-c:a", "alac", "-sample_fmt", "s16p")]
    [InlineData("a.wv", 24, "-c:a", "wavpack", "-sample_fmt", "s32p", "-bits_per_raw_sample", "24")]
    [InlineData("a.wv", 16, "-c:a", "wavpack", "-sample_fmt", "s16p")]
    [InlineData("a.aiff", 24, "-c:a", "pcm_s24be")]
    [InlineData("a.wav", 24, "-c:a", "pcm_f32le")]
    [InlineData("a.wav", 16, "-c:a", "pcm_s16le")]
    [InlineData("a.dsf", 24)]
    public async Task Convert_SameAsSource_NeverLosesBits(string name, int bits, params string[] codec)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(async f =>
        {
            var file = Path.Combine(f, name);
            if (codec.Length == 0)
                DsfFile.Write(file, 1);
            else
                await Run("ffmpeg", ["-v", "error", "-f", "lavfi", "-i", "sine=d=1", .. codec, file]);
            return file;
        });
        async Task Has(ConvertFormat format, string entry) =>
            Assert.Contains(entry, await Probe(await Converted(convert, id, path, new() { Format = format }), "stream=codec_name,bits_per_raw_sample"));

        await Has(ConvertFormat.Aiff, $"codec_name=pcm_s{bits}be");
        await Has(ConvertFormat.Flac, $"bits_per_raw_sample={bits}");
        // With no depth from the scan, ffprobe says it
        await TestDatabase.Context.AudioFiles.Where(a => a.FilePath == path).Select(a => a.AudioMetadata).ExecuteUpdateAsync(s => s.SetProperty(m => m.BitDepth, (int?)null));
        TestDatabase.Context.ChangeTracker.Clear();
        await Has(ConvertFormat.Aiff, $"codec_name=pcm_s{bits}be");
    }

    [SkippableFact]
    public async Task Convert_TheCover_IsTheFilesOwnElseTheAlbums()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(async f =>
        {
            await File.WriteAllBytesAsync(Path.Combine(f, "cover.png"), await TagFixtures.Picture(f, "blue", "600x600"));
            return await TagFixtures.Flac(f);
        });
        var folder = await File.ReadAllBytesAsync(Path.Combine(_root, "Loose", "cover.png"));
        var own = Assert.Single(TagWriter.Read(path)!.Pictures).Data;
        Assert.Equal(own, Assert.Single(TagWriter.Read(await Converted(convert, id, path, V0))!.Pictures).Data);
        Assert.Empty(TagWriter.Read(await Converted(convert, id, path, V0 with { Cover = false }))!.Pictures);

        // Without its own, the album's: here the folder's picture, at full size
        await new TagWriter(NullLogger<TagWriter>.Instance).WriteAsync(path, new TagChanges(new Dictionary<string, string?>(), new CoverChange(null)), null, CancellationToken.None);
        await Scan();
        Assert.Equal(folder, Assert.Single(TagWriter.Read(await Converted(convert, id, path, V0))!.Pictures).Data);
    }

    [SkippableTheory]
    [InlineData("mp3-2")]
    [InlineData("mp3-3")]
    [InlineData("mp3-4")]
    [InlineData("m4a")]
    [InlineData("ogg")]
    [InlineData("opus")]
    public async Task Convert_ALossyFileCopied_KeepsItsAudioAndOtherAppsData(string type)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(async f =>
        {
            await File.WriteAllBytesAsync(Path.Combine(f, "cover.png"), await TagFixtures.Picture(_root, "blue", "300x300"));
            return type switch
            {
                "m4a" => await TagFixtures.Mp4(f, new()),
                "ogg" => await TagFixtures.Ogg(f, "vorbis", "a.ogg"),
                "opus" => await TagFixtures.Ogg(f, "opus", "a.opus"),
                _ => await TagFixtures.Mp3(f, type[^1] - '0'),
            };
        });
        var source = TagWriter.Read(path)!;
        Assert.NotEmpty(source.AppData);
        async Task<FileTags> Copy(ConvertOptionsDto options)
        {
            var copy = await Converted(convert, id, path, options);
            Assert.Equal(Path.GetExtension(path), Path.GetExtension(copy));
            Assert.Equal(TagWriter.AudioDigest(path), TagWriter.AudioDigest(copy));
            var tags = TagWriter.Read(copy)!;
            Assert.Equal(source.AppData.Select(a => (a.Name, System.Convert.ToHexString(a.Data))), tags.AppData.Select(a => (a.Name, System.Convert.ToHexString(a.Data))));
            if (type.StartsWith("mp3"))
                Assert.Equal(type[^1] - '0', (await File.ReadAllBytesAsync(copy))[3]);
            return tags;
        }

        // Nothing to change: the very same bytes, with the preset at 2.3
        Assert.Equal(await File.ReadAllBytesAsync(path), await File.ReadAllBytesAsync(await Converted(convert, id, path, V0)));
        Assert.Equal(source.Tags, (await Copy(V0)).Tags);
        var noTags = await Copy(V0 with { Tags = false });
        Assert.Empty(noTags.Tags);
        Assert.Equal(source.Pictures.Count, noTags.Pictures.Count);
        var noCover = await Copy(V0 with { Cover = false });
        Assert.Equal(source.Tags, noCover.Tags);
        Assert.Null(CoverPlace.In(noCover.Pictures));
        var neither = await Copy(V0 with { Tags = false, Cover = false });
        Assert.Empty(neither.Tags);
        Assert.Null(CoverPlace.In(neither.Pictures));

        // Without a cover of its own it gets the album's
        await new TagWriter(NullLogger<TagWriter>.Instance).WriteAsync(path, new TagChanges(new Dictionary<string, string?>(), new CoverChange(null)), null, CancellationToken.None);
        await Scan();
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(_root, "Loose", "cover.png")), CoverPlace.In((await Copy(V0)).Pictures)!.Data);

        // Convert, not copy: the preset's own format
        Assert.Equal(".mp3", Path.GetExtension(await Converted(convert, id, path, V0 with { CopyLossy = false })));
    }

    [SkippableFact]
    public async Task Convert_ACopyWithATagChangedOnlyInCoral_HasIt()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(f => TagFixtures.Mp3(f, 3));
        await Service().Save(_user, [Change(id, ("title", "Only here"))], SaveTarget.Coral, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal("Only here", TagWriter.Read(await Converted(convert, id, path, V0))!["title"]);
        Assert.Equal("Only here", TagWriter.Read(await Converted(convert, id, path, V0 with { CopyLossy = false }))!["title"]);
        Assert.Equal("Only here", Assert.Single(await convert.Tracks(new([id]), CancellationToken.None)).Tags["title"]);
    }

    [SkippableTheory]
    [InlineData("wma")]
    [InlineData("damaged")]
    public async Task Convert_ALossyFileCoralCantWrite_IsCopiedAsItIs(string type)
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(async f =>
        {
            if (type == "wma")
                return await TagFixtures.Wma(f);
            // ID3v2.4 with an extended header: a form Coral doesn't write
            var mp3 = await TagFixtures.Mp3(f, 4);
            var bytes = await File.ReadAllBytesAsync(mp3);
            bytes[5] |= 0x40;
            await File.WriteAllBytesAsync(mp3, bytes);
            return mp3;
        });

        var copy = await Converted(convert, id, path, V0 with { Tags = false, Cover = false });

        Assert.Equal(await File.ReadAllBytesAsync(path), await File.ReadAllBytesAsync(copy));
    }

    [SkippableFact]
    public async Task Convert_CancelledOrUnreadable_LeavesNothing()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, path, id) = await StartWith(f => Flac(f, new() { ["title"] = "Tide" }));
        using var stop = new CancellationTokenSource();
        var running = convert.Make(id, V0, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        NoConversionsLeft();

        await File.WriteAllTextAsync(path, "no music");
        await Assert.ThrowsAsync<ApplicationException>(() => convert.Make(id, V0, CancellationToken.None));
        File.Delete(path);
        Assert.Null(await convert.Make(id, V0, CancellationToken.None));
        Assert.False(Assert.Single(await convert.Tracks(new([id]), CancellationToken.None)).Readable);
        Assert.Null(await convert.Make(Guid.NewGuid(), V0, CancellationToken.None));
        NoConversionsLeft();
    }

    [SkippableFact]
    public async Task Convert_OtherFiles_AreOnlyPicturesAndTextsInTheTracksFolder()
    {
        Ffmpeg.SkipUnlessInstalled();
        var (convert, _, id) = await StartWith(async f =>
        {
            foreach (var name in new[] { "cover.jpg", "Back.JPG", "rip.log", "tool.exe", ".hidden.jpg" })
                await File.WriteAllTextAsync(Path.Combine(f, name), name);
            await File.WriteAllTextAsync(Path.Combine(_root, "outside.jpg"), "outside");
            if (!System.OperatingSystem.IsWindows())
                File.CreateSymbolicLink(Path.Combine(f, "link.jpg"), Path.Combine(_root, "outside.jpg"));
            return await Flac(f, new() { ["title"] = "Tide" });
        });

        async Task<IEnumerable<string>> Listed(params string[] patterns) =>
            Assert.Single(await convert.Tracks(new([id], [.. patterns]), CancellationToken.None)).OtherFiles.Order(StringComparer.Ordinal);
        Assert.Equal(["Back.JPG", "cover.jpg"], await Listed("*.jpg"));
        Assert.Equal(["Back.JPG", "cover.jpg", "rip.log"], await Listed("*"));
        Assert.Empty(await Listed());
        Assert.Equal(Path.Combine(_root, "Loose", "cover.jpg"), await convert.OtherFile(id, "cover.jpg", CancellationToken.None));
        foreach (var name in new[] { "../outside.jpg", @"..\outside.jpg", "tool.exe", "link.jpg", ".hidden.jpg", "a.flac", "none.jpg", Path.Combine(_root, "outside.jpg") })
            Assert.Null(await convert.OtherFile(id, name, CancellationToken.None));

        var part = $".coral-{Guid.NewGuid():N}.part";
        Assert.False(await convert.IsBeside(id, part, CancellationToken.None));
        await File.WriteAllTextAsync(Path.Combine(_root, "Loose", part), "");
        Assert.True(await convert.IsBeside(id, part, CancellationToken.None));
        Assert.Null(await convert.IsBeside(id, "cover.jpg", CancellationToken.None));
        Assert.Null(await convert.IsBeside(Guid.NewGuid(), part, CancellationToken.None));
    }

    [Theory]
    [InlineData(ConvertFormat.Mp3, 0, null, null, 3, true)]
    [InlineData(ConvertFormat.Mp3, null, 320, null, 4, true)]
    [InlineData(ConvertFormat.Aiff, null, null, null, 3, true)]
    [InlineData(ConvertFormat.Mp3, null, null, null, 3, false)]
    [InlineData(ConvertFormat.Mp3, 10, null, null, 3, false)]
    [InlineData(ConvertFormat.Aac, null, null, null, 3, false)]
    [InlineData(ConvertFormat.Aac, null, 9999, null, 3, false)]
    [InlineData(ConvertFormat.Wav, null, null, 20, 3, false)]
    [InlineData(ConvertFormat.Mp3, 0, null, null, 2, false)]
    public void Convert_OptionsOutOfRange_HaveAReason(ConvertFormat format, int? vbr, int? bitrate, int? bits, int id3, bool right) =>
        Assert.Equal(right, ConvertService.Problem(new() { Format = format, Vbr = vbr, Bitrate = bitrate, Bits = bits, Id3 = id3 }) == null);
}
