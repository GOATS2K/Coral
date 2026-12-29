using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Services.Tagging;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// Convert from start to end, with the built-in server and real files: a DJ's preset (MP3 V0, ID3v2.3, year and album folders,
/// the cover, *.jpg), read back with ffprobe. No source ever changes.
/// </summary>
[Collection(nameof(OnThisComputer))]
public class ConvertTests(FirstStart first) : IAsyncLifetime
{
    private static readonly ConvertPreset Usb = ConvertPreset.ReadyMade[0] with
    {
        Name = "USB", Template = "{year?} - {album?}/{track? - }{artist} - {title}", OtherFiles = "*.jpg", Existing = ExistingFile.Skip,
    };

    private readonly string _music = Path.Combine(TestFolders.Music, "Convert");
    private readonly string _stick = TestFolders.New("stick");
    private readonly Converter _converter = new();
    private AppShell _app = null!;
    private ICoralApi _api = null!;
    private Dictionary<string, Guid> _ids = [];
    private Dictionary<string, string> _before = [];

    public async Task InitializeAsync()
    {
        var made = TestFolders.New("convert-sources");
        // Album: its own cover, a cover.jpg beside it, and tags Coral has no field for
        await Ffmpeg("-f", "lavfi", "-i", "color=red:s=700x700", "-frames:v", "1", Path.Combine(made, "red.png"));
        await Tune(Path.Combine(made, "Album", "01.flac"), Path.Combine(made, "red.png"), "title=Høst: 秋/🌊", "artist=AC/DC", "album=Orbits", "date=2026-03-01", "track=1/2",
            "PUBLISHER=Tide Records", "CATALOGNUMBER=T1", "ISRC=GBAAA2600001", "UPC=5054289467998", "composer=Co", "energy=7");
        await Tune(Path.Combine(made, "Album", "02.flac"), null, "title=Low", "artist=AC/DC", "album=Orbits", "date=2026-03-01", "track=2/2");
        await Ffmpeg("-f", "lavfi", "-i", "color=blue:s=900x900", "-frames:v", "1", Path.Combine(made, "Album", "cover.jpg"));
        // Loose tunes: no album, no number, no cover; and an MP3 that already has the name the template gives it
        await Tune(Path.Combine(made, "Loose", "loose.flac"), null, "title=Alone", "artist=Moon Band", "date=2026");
        await Ffmpeg("-f", "lavfi", "-i", "sine=d=2", "-c:a", "libmp3lame", "-id3v2_version", "3", "-metadata", "title=Mine", "-metadata", "artist=Moon Band", "-metadata", "album=Set",
            "-metadata", "date=2025", "-metadata", "track=1", Made(Path.Combine(made, "2025 - Set", "01 - Moon Band - Mine.mp3")));
        foreach (var folder in Directory.GetDirectories(made)) Copy(folder, Path.Combine(_music, Path.GetFileName(folder)));

        _app = AppShell.Create();
        await _app.Shell.Start();
        _api = _app.Shell.Api!;
        await TagChangeTests.Until(async () =>
        {
            var tracks = (await _api.TrackPage(TrackSort.Title, "", 0, 500)).Tracks;
            _ids = new[] { "Høst: 秋/🌊", "Low", "Alone", "Mine" }.Where(t => tracks.Any(x => x.Title == t)).ToDictionary(t => t, t => tracks.First(x => x.Title == t).Id);
            return _ids.Count == 4;
        }, "the scan of the sources");
        _before = Hashes();
    }

    public async Task DisposeAsync()
    {
        Directory.Delete(_music, recursive: true);
        // The other tests expect the library as it was.
        await TagChangeTests.Until(async () => (await _api.AllAlbums()).Count == first.Albums.Count, "the library as it was");
        await _app.Close();
    }

    private static string Made(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    private static async Task<string> Run(string program, IEnumerable<string> args)
    {
        using var process = Process.Start(new ProcessStartInfo(program, args) { RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    private static Task Ffmpeg(params string[] args) => Run("ffmpeg", ["-v", "error", "-nostdin", "-y", .. args]);

    private static Task Tune(string path, string? cover, params string[] tags) => Ffmpeg([
        "-f", "lavfi", "-i", "sine=d=2:r=44100", .. cover is null ? [] : new[] { "-i", cover, "-map", "0:a", "-map", "1", "-c:v", "copy", "-disposition:v", "attached_pic" },
        "-c:a", "flac", .. tags.SelectMany(t => new[] { "-metadata", t }), Made(path)]);

    /// <summary>Every file in the music folder, by its path.</summary>
    private Dictionary<string, string> Hashes() => Directory.EnumerateFiles(_music, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(_music, f), f => System.Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

    private async Task<ConvertResult> Convert(ConvertPreset preset, string folder, params string[] titles)
    {
        var tracks = await _api.ConvertTracks(titles.Select(t => _ids[t]).ToList(), preset.OtherFilePatterns);
        return await _converter.Run(new ConvertJob(_api, preset, folder, ConvertNames.For(preset, tracks)), _ => { }, CancellationToken.None);
    }

    private static List<string> Files(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public async Task TheUsersPreset_FromStartToEnd()
    {
        var result = await Convert(Usb, _stick, [.. _ids.Keys]);

        Assert.Empty(result.Failed);
        Assert.Equal((4, 0), (result.Made, result.Skipped));
        const string host = "2026 - Orbits/01 - AC-DC - Høst- 秋-🌊.mp3";
        Assert.Equal(new[] { "2025 - Set/01 - Moon Band - Mine.mp3", host, "2026 - Orbits/02 - AC-DC - Low.mp3", "2026 - Orbits/cover.jpg", "2026 -/Moon Band - Alone.mp3" }
            .Order(StringComparer.Ordinal), Files(_stick));

        var path = Path.Combine(_stick, host);
        Assert.Equal("ID3\u0003"u8.ToArray(), (await File.ReadAllBytesAsync(path))[..4]);
        using var seen = JsonDocument.Parse(await Run("ffprobe", ["-v", "error", "-show_format", "-show_streams", "-of", "json", path]));
        var streams = seen.RootElement.GetProperty("streams").EnumerateArray().ToList();
        Assert.Equal(["mp3", "png"], streams.Select(s => s.GetProperty("codec_name").GetString()));
        Assert.Equal(700, streams[1].GetProperty("width").GetInt32());
        var format = seen.RootElement.GetProperty("format");
        Assert.InRange(double.Parse(format.GetProperty("duration").GetString()!, System.Globalization.CultureInfo.InvariantCulture), 1.95, 2.1);
        var tags = format.GetProperty("tags").EnumerateObject().ToDictionary(t => t.Name.ToLowerInvariant(), t => t.Value.GetString());
        foreach (var (key, value) in new Dictionary<string, string>
                 {
                     ["title"] = "Høst: 秋/🌊", ["artist"] = "AC/DC", ["publisher"] = "Tide Records", ["catalognumber"] = "T1", ["tsrc"] = "GBAAA2600001", ["upc"] = "5054289467998",
                     ["composer"] = "Co", ["energy"] = "7", ["track"] = "1/2",
                 })
            Assert.Equal((key, value), (key, tags.GetValueOrDefault(key)));

        // The second track has no cover of its own: the album's, at full size. The loose tune has none to get
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(_music, "Album", "cover.jpg")), Assert.Single(TagWriter.Read(Path.Combine(_stick, "2026 - Orbits", "02 - AC-DC - Low.mp3"))!.Pictures).Data);
        Assert.Empty(TagWriter.Read(Path.Combine(_stick, "2026 -", "Moon Band - Alone.mp3"))!.Pictures);
        Assert.Equal(_before, Hashes());

        // The same again makes nothing new, and one that is missing alone
        Assert.Equal((0, 4), await Convert(Usb, _stick, [.. _ids.Keys]) is var again ? (again.Made, again.Skipped) : default);
        File.Delete(path);
        Assert.Equal((1, 3), await Convert(Usb, _stick, [.. _ids.Keys]) is var third ? (third.Made, third.Skipped) : default);
    }

    /// <summary>
    /// The music folder as the target and Replace on: the template gives the MP3 its own name in its own folder. The audio is
    /// copied, so the new file would take its source's place.
    /// </summary>
    [Fact]
    public async Task IntoTheMusicFolderWithReplace_NoSourceChanges()
    {
        var target = _music;
        if (!OperatingSystem.IsWindows())
        {
            // Also by a path the server doesn't know
            target = Path.Combine(TestFolders.New("link"), "music");
            Directory.CreateSymbolicLink(target, _music);
        }
        foreach (var folder in new[] { _music, target })
        {
            var result = await Convert(Usb with { Existing = ExistingFile.Replace, OtherFiles = "" }, folder, "Mine");
            Assert.Equal(("This is the source file.", 0), (Assert.Single(result.Failed).Reason, result.Made));
            Assert.Equal(_before, Hashes());
        }
        // With tags off the bytes would differ, and a copy elsewhere is replaced
        await Convert(Usb with { Tags = false, Existing = ExistingFile.Replace }, _stick, "Mine");
        Assert.Equal(1, (await Convert(Usb with { Existing = ExistingFile.Replace }, _stick, "Mine")).Made);
        Assert.Equal("Mine", TagWriter.Read(Path.Combine(_stick, "2025 - Set", "01 - Moon Band - Mine.mp3"))!["title"]);
        Assert.Equal(_before, Hashes());
    }

    /// <summary>
    /// The library's track is a link in a set's folder, to another link, to the real file in an album: the new file's place is the
    /// real file, then the link between. Both have the name the template gives, and the picked link another one.
    /// </summary>
    [Fact]
    public async Task ALinkedSource_IsNeverReplacedWhereItLeads()
    {
        if (OperatingSystem.IsWindows()) return; // links need rights there
        string real = TestFolders.New("real"), between = TestFolders.New("between"), set = Path.Combine(_music, "Loose", "link.mp3");
        const string name = "Moon Band - Linked.mp3";
        await Ffmpeg("-f", "lavfi", "-i", "sine=d=2", "-c:a", "libmp3lame", "-metadata", "title=Linked", "-metadata", "artist=Moon Band", Path.Combine(real, name));
        File.CreateSymbolicLink(Path.Combine(between, name), Path.GetRelativePath(between, Path.Combine(real, name)));
        File.CreateSymbolicLink(set, Path.Combine(between, name));
        await TagChangeTests.Until(async () =>
        {
            if ((await _api.TrackPage(TrackSort.Title, "Linked", 0, 50)).Tracks.FirstOrDefault(t => t.Title == "Linked") is { } track) _ids["Linked"] = track.Id;
            return _ids.ContainsKey("Linked");
        }, "the scan of the link");
        var before = await File.ReadAllBytesAsync(Path.Combine(real, name));
        // Without the tags the new bytes differ
        var preset = Usb with { Template = "{artist} - {title}", Existing = ExistingFile.Replace, Tags = false };

        foreach (var folder in new[] { real, between })
        {
            var result = await Convert(preset, folder, "Linked");
            Assert.Equal(("This is the source file.", 0), (Assert.Single(result.Failed).Reason, result.Made));
            Assert.Equal(before, await File.ReadAllBytesAsync(Path.Combine(real, name)));
            Assert.Equal([name], Files(folder));
        }
        Assert.NotNull(new FileInfo(Path.Combine(between, name)).LinkTarget);
        // An earlier copy elsewhere is still replaced
        await File.WriteAllTextAsync(Path.Combine(_stick, name), "an earlier copy");
        Assert.Equal(1, (await Convert(preset, _stick, "Linked")).Made);
    }

    [Fact]
    public async Task ASourceThatCantBeRead_IsListed_AndCancelLeavesNoHalfFile()
    {
        // The tags stay, and nothing in the file says what its audio is
        var broken = await File.ReadAllBytesAsync(Path.Combine(_music, "Loose", "loose.flac"));
        Array.Clear(broken, 8, 34);
        await File.WriteAllBytesAsync(Path.Combine(_music, "Loose", "loose.flac"), broken);
        var result = await Convert(Usb, _stick, "Alone", "Low");
        Assert.Equal("loose.flac: Coral can’t read this file.", Assert.Single(result.Failed.Select(f => $"{f.FileName}: {f.Reason}")));
        Assert.Equal(1, result.Made);

        using var stop = new CancellationTokenSource();
        var tracks = await _api.ConvertTracks([_ids["Mine"], _ids["Høst: 秋/🌊"]], []);
        var folder = TestFolders.New("cancelled");
        var running = _converter.Run(new ConvertJob(_api, Usb with { CopyLossy = false }, folder, ConvertNames.For(Usb, tracks)), _ => stop.CancelAfter(20), stop.Token);
        Assert.True((await running).Stopped);
        Assert.DoesNotContain(Files(folder), f => f.EndsWith(".part"));
        await AppShell.Until(() => Directory.GetFiles(Path.Combine(TestFolders.Data, "Transcodes"), "convert-*").Length == 0, "the server's own files to go");
    }
}
