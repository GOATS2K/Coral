using System.Net;
using System.Text;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Convert's names and files, with a fake server: what goes where, and what never happens to a file that is there.</summary>
public sealed class ConverterTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, $"convert-{Guid.NewGuid():N}");
    private readonly ICoralApi _api = Substitute.For<ICoralApi>();
    private readonly Converter _converter = new();
    private static readonly ConvertPreset Preset = ConvertPreset.ReadyMade[0] with { Existing = ExistingFile.Skip };

    public ConverterTests()
    {
        Directory.CreateDirectory(_root);
        Serve(id => Encoding.UTF8.GetBytes($"new {id}"));
        _api.ConvertOtherFile(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.ArgAt<Stream>(2).WriteAsync(Encoding.UTF8.GetBytes($"other {ci.ArgAt<Guid>(0)}")).AsTask());
        _api.IsBesideTrack(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Serve(Func<Guid, byte[]> bytes) => _api.ConvertTrack(Arg.Any<Guid>(), Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
        .Returns(ci => ci.ArgAt<Stream>(2).WriteAsync(bytes(ci.ArgAt<Guid>(0))).AsTask());

    private static ConvertTrackDto Track(string title, string file = "source.flac", string? album = null, string? track = null, string artist = "Moon Band", bool lossy = false,
        params string[] others)
    {
        var tags = new Dictionary<string, string> { ["artist"] = artist, ["title"] = title };
        if (album is not null) tags["album"] = album;
        if (track is not null) tags["track"] = track;
        return new ConvertTrackDto { TrackId = Guid.NewGuid(), FileName = file, SourceNames = [file], Readable = true, Lossy = lossy, Tags = tags, OtherFiles = others };
    }

    private Task<ConvertResult> Run(ConvertPreset preset, params ConvertTrackDto[] tracks) =>
        _converter.Run(new ConvertJob(_api, preset, _root, ConvertNames.For(preset, tracks)), _ => { }, CancellationToken.None);

    private List<string> Files() => Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(_root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();

    private string Text(string name) => File.ReadAllText(Path.Combine(_root, name));

    // MARK: Names

    [Theory]
    [InlineData("AC/DC: \"Høst\" 海?", "AC-DC- -Høst- 海-.mp3")]
    [InlineData("Tide 🌊.", "Tide 🌊.mp3")]
    [InlineData("CON", "CON_.mp3")]
    [InlineData("nul.x", "nul_.x.mp3")]
    [InlineData("Console", "Console.mp3")]
    public void NamesFitEverySystem(string title, string name) =>
        Assert.Equal(name, Assert.Single(ConvertNames.For(Preset with { Template = "{title}" }, [Track(title)])).Name);

    [Fact]
    public void ALongNameIsCutAtAWholeCharacter()
    {
        var name = Assert.Single(ConvertNames.For(Preset with { Template = "{title}" }, [Track(string.Concat(Enumerable.Repeat("👩‍🎤", 40)))])).Name;
        Assert.InRange(Encoding.UTF8.GetByteCount(name), 240, 255);
        Assert.Equal(string.Concat(Enumerable.Repeat("👩‍🎤", 22)) + ".mp3", name);
    }

    [Fact]
    public void TheUsersTemplateNamesAnAlbumAndALooseTune()
    {
        var album = Track("Tide", album: "Low", track: "1/9");
        album = album with { Tags = album.Tags.Append(new("date", "2026-01-02")).ToDictionary() };
        var names = ConvertNames.For(Preset with { Template = "{year?} - {album?}/{track? - }{artist} - {title}" }, [album, Track("Loose"), Track("Copied", "x.M4A", lossy: true), Track("")]);
        Assert.Equal(["2026 - Low/01 - Moon Band - Tide.mp3", "-/Moon Band - Loose.mp3", "-/Moon Band - Copied.m4a"], names.Take(3).Select(n => $"{n.Folder}/{n.Name}"));
        Assert.Equal("Title is empty", names[3].Problem);
    }

    [Theory]
    [InlineData("Rose", "ROSE", true)]
    [InlineData("Ros\u00e9", "Rose\u0301", true)]
    [InlineData("Rose", "Ros\u00e9", false)]
    public async Task EqualNamesIgnoreCaseAndUnicodeForm_AndAccentsCount(string first, string second, bool equal)
    {
        var result = await Run(Preset, Track(first), Track(second));
        Assert.Equal(equal ? 1 : 2, result.Made);
        if (equal) Assert.Equal("Another track has this name.", Assert.Single(result.Failed).Reason);
    }

    // MARK: Files

    [Fact]
    public async Task AFileThatIsThere_StaysWithSkip_AndIsNewWithReplace()
    {
        var track = Track("Tide");
        await File.WriteAllTextAsync(Path.Combine(_root, "Moon Band - Tide.mp3"), "old");
        var skip = await Run(Preset, track, Track("Low"));
        Assert.Equal((1, 1, 0, "old"), (skip.Made, skip.Skipped, skip.Failed.Count, Text("Moon Band - Tide.mp3")));
        var replace = await Run(Preset with { Existing = ExistingFile.Replace }, track);
        Assert.Equal((1, $"new {track.TrackId}"), (replace.Made, Text("Moon Band - Tide.mp3")));
        // No file has a source's name: the server isn't asked
        await _api.DidNotReceive().IsBesideTrack(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Moon Band - Tide.mp3")]
    [InlineData("MOON band - tide.MP3")]
    public async Task ReplaceNeverWritesOverASource(string source)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "Moon Band - Tide.mp3"), "the source");
        var other = Track("Low", source);
        var part = "";
        _api.IsBesideTrack(other.TrackId, Arg.Do<string>(p => part = p), Arg.Any<CancellationToken>()).Returns(true);

        var result = await Run(Preset with { Existing = ExistingFile.Replace }, Track("Tide", source.ToUpperInvariant()), other);

        Assert.Equal(("the source", 1), (Text("Moon Band - Tide.mp3"), result.Made));
        Assert.Equal("This is the source file.", Assert.Single(result.Failed).Reason);
        Assert.Matches(@"\A\.coral-[0-9a-f]{32}\.part\z", part);
        Assert.DoesNotContain(Files(), f => f.Contains(".part"));
    }

    [Fact]
    public async Task WithNoAnswerAboutTheSource_NothingIsReplaced()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "Moon Band - Tide.mp3"), "old");
        _api.IsBesideTrack(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<bool>(_ => throw new CoralApiException(new ApiError { Error = "?" }, HttpStatusCode.NotFound));
        var result = await Run(Preset with { Existing = ExistingFile.Replace }, Track("Tide", "Moon Band - Tide.mp3"));
        Assert.Equal(("old", "Can’t reach the server."), (Text("Moon Band - Tide.mp3"), Assert.Single(result.Failed).Reason));
    }

    [Fact]
    public async Task AnEarlierCopyWithTheSourcesName_IsReplaced()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "Moon Band - Tide.mp3"), "an earlier copy");
        var track = Track("Tide", "Moon Band - Tide.mp3", lossy: true);
        Assert.Equal(1, (await Run(Preset with { Existing = ExistingFile.Replace }, track)).Made);
        Assert.Equal($"new {track.TrackId}", Text("Moon Band - Tide.mp3"));
    }

    [Fact]
    public async Task OtherFilesGoAlongOnce_AndOneThatIsThereAlwaysStays()
    {
        var preset = Preset with { Template = "{album}/{title}", Existing = ExistingFile.Replace };
        Directory.CreateDirectory(Path.Combine(_root, "High"));
        await File.WriteAllTextAsync(Path.Combine(_root, "High", "cover.jpg"), "High's own");
        var result = await Run(preset, Track("A", album: "Low", others: ["cover.jpg"]), Track("B", album: "Low", others: ["cover.jpg", "../out.jpg"]), Track("C", album: "High", others: ["cover.jpg"]));
        Assert.Equal((3, 0), (result.Made, result.Failed.Count));
        Assert.Equal(["High/C.mp3", "High/cover.jpg", "Low/..-out.jpg", "Low/A.mp3", "Low/B.mp3", "Low/cover.jpg"], Files());
        Assert.Equal("High's own", Text("High/cover.jpg"));
    }

    [Fact]
    public async Task ABadFileIsListed_AndTheOthersAreMade()
    {
        var bad = Track("Bad", "bad.flac");
        var noEncoder = Track("None", "none.flac");
        _api.ConvertTrack(bad.TrackId, Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(async ci =>
        {
            await ci.ArgAt<Stream>(2).WriteAsync("half"u8.ToArray());
            throw new CoralApiException(new ApiError { Error = "log" }, HttpStatusCode.InternalServerError);
        });
        _api.ConvertTrack(noEncoder.TrackId, Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new CoralApiException(new ApiError { Error = "log" }, HttpStatusCode.ServiceUnavailable));
        var result = await Run(Preset, bad, Track("Tide"), noEncoder, Track("Gone") with { Readable = false });
        Assert.Equal(["bad.flac: Coral can’t read this file.", "none.flac: The server can’t make MP3 files.", "source.flac: Coral can’t read this file."],
            result.Failed.Select(f => $"{f.FileName}: {f.Reason}"));
        Assert.Equal(["Moon Band - Tide.mp3"], Files());
    }

    [LinuxTheory]
    [InlineData("{title}")]
    [InlineData("{album?/}{title}")]
    public async Task AFolderCoralCantWriteTo_HasItsOwnReason(string template)
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var result = await Run(Preset with { Template = template }, Track("Tide", album: "Low"));
            Assert.Equal("Coral may not change files in this folder.", Assert.Single(result.Failed).Reason);
        }
        finally
        {
            File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private sealed class FullDisk : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new IOException("No space left on device", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
    }

    [Theory]
    [InlineData("disk", "The disk is full.")]
    [InlineData("folder", "Can’t find the folder.")]
    [InlineData("server", "Can’t reach the server.")]
    public async Task WhenNothingCanBeWrittenAnyMore_ItEndsWithOneReason(string gone, string reason)
    {
        int calls = 0, fetches = 0;
        // The first file fails at once. The others wait for the stop, so a busy computer can't get through all of them first.
        _api.ConvertTrack(Arg.Any<Guid>(), Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(async ci =>
        {
            if (Interlocked.Increment(ref fetches) > 1) await Task.Delay(TimeSpan.FromSeconds(10), ci.ArgAt<CancellationToken>(3));
            if (gone == "server") throw CoralApiException.UnreachableServer(new HttpRequestException("gone"));
            await ci.ArgAt<Stream>(2).WriteAsync("new"u8.ToArray());
        });
        var converter = new Converter
        {
            Create = path =>
            {
                Interlocked.Increment(ref calls);
                if (gone == "folder" && Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
                return gone == "disk" ? new FullDisk() : gone == "folder" ? throw new DirectoryNotFoundException(path) : File.Create(path);
            },
        };
        var tracks = Enumerable.Range(0, 100).Select(i => Track($"T{i}")).ToArray();
        var result = await converter.Run(new ConvertJob(_api, Preset, _root, ConvertNames.For(Preset, tracks)), _ => { }, CancellationToken.None);
        Assert.Equal((0, 100, false), (result.Made, result.Failed.Count, result.Stopped));
        Assert.All(result.Failed, f => Assert.Equal(reason, f.Reason));
        Assert.InRange(calls, 1, 20);
        // Never made again: whatever is at that path now is no stick
        Assert.Equal(gone != "folder", Directory.Exists(_root));
        Directory.CreateDirectory(_root);
        Assert.Empty(Files());
    }

    [Fact]
    public async Task CancelLeavesNoHalfFile_AndTheNextRunCleansUpAfterACrash()
    {
        using var stop = new CancellationTokenSource();
        var tracks = Enumerable.Range(0, 20).Select(i => Track($"T{i}")).ToArray();
        _api.ConvertTrack(Arg.Any<Guid>(), Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(async ci =>
        {
            await ci.ArgAt<Stream>(2).WriteAsync("half"u8.ToArray());
            if (Array.FindIndex(tracks, t => t.TrackId == ci.ArgAt<Guid>(0)) < 3) return;
            await stop.CancelAsync();
            await Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(3));
        });
        var result = await _converter.Run(new ConvertJob(_api, Preset, _root, ConvertNames.For(Preset, tracks)), _ => { }, stop.Token);
        Assert.True(result.Stopped);
        Assert.Equal(result.Made, Files().Count);
        Assert.All(Files(), f => Assert.EndsWith(".mp3", f));

        string crash = Path.Combine(_root, $".coral-{Guid.NewGuid():N}.part"), users = Path.Combine(_root, ".coral-mine.part");
        await File.WriteAllTextAsync(crash, "");
        await File.WriteAllTextAsync(users, "");
        Serve(_ => [1]);
        await Run(Preset, Track("New"));
        Assert.False(File.Exists(crash));
        Assert.True(File.Exists(users));
    }

    [Fact]
    public async Task ASecondConversionWaitsForTheFirst()
    {
        var hold = new TaskCompletionSource();
        var slow = Track("Slow");
        _api.ConvertTrack(slow.TrackId, Arg.Any<ConvertPreset>(), Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(hold.Task);
        var first = Run(Preset, slow);
        var second = Run(Preset, Track("Next"));
        await Task.Delay(100);
        Assert.False(second.IsCompleted);
        hold.SetResult();
        Assert.Equal((1, 1), ((await first).Made, (await second).Made));
    }
}
