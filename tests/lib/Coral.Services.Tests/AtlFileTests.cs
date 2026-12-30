using CliWrap;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using SkiaSharp;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// ATL stops at the first short read, so a drive that gives a file in portions (network, mounted, cloud) gave Coral
/// the first part of a picture. These read files through a stream that returns portions, as such a drive does.
/// </summary>
public class AtlFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"coral-atl-file-{Guid.NewGuid()}");
    private readonly string _flacSource = Path.Combine(AppContext.BaseDirectory, "Content",
        "Mars - Who Discovered Me - 2023 - FLAC", "01 - Mars - Gallileo (feat. Copernicus) (NASA Remix).flac");

    public AtlFileTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    /// <summary>A read-only file whose Read returns at most <paramref name="portion"/> bytes.</summary>
    private sealed class PortionStream(string path, int portion) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, portion));
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, portion)]);
    }

    /// <summary>A noise JPEG of about 300 KB: noise doesn't compress, so it is far larger than any portion.</summary>
    private static byte[] LargePicture()
    {
        using var bitmap = new SKBitmap(500, 500);
        var random = new Random(470);
        var pixels = new byte[500 * 500 * 4];
        random.NextBytes(pixels);
        for (var i = 3; i < pixels.Length; i += 4)
            pixels[i] = 255;
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        var bytes = data.ToArray();
        Assert.True(bytes.Length > 200_000, $"the picture is only {bytes.Length} bytes");
        return bytes;
    }

    private async Task<string> Make(string fileName, params string[] args)
    {
        var path = Path.Combine(_directory, fileName);
        await Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", _flacSource, "-map", "0:a:0", "-t", "5", .. args, "-y", path])
            .ExecuteAsync();
        return path;
    }

    /// <summary>A test file with the large picture as its front cover (ATL writes it; only this copy changes).</summary>
    private async Task<string> WithPicture(string fileName, byte[] picture, params string[] args)
    {
        var path = await Make(fileName, args);
        var track = new ATL.Track(path) { Title = "Whole", Album = "Portions", Artist = "Drive" };
        track.EmbeddedPictures.Add(ATL.PictureInfo.fromBinaryData(picture, ATL.PictureInfo.PIC_TYPE.Front));
        Assert.True(await track.SaveAsync());
        return path;
    }

    public static TheoryData<string, string[], int> Formats()
    {
        var data = new TheoryData<string, string[], int>();
        foreach (var portion in new[] { 4 * 1024, 64 * 1024 })
        {
            data.Add("a.mp3", ["-c:a", "libmp3lame", "-b:a", "192k"], portion);
            data.Add("a.flac", ["-c:a", "flac"], portion);
            data.Add("a.m4a", ["-c:a", "aac", "-b:a", "128k"], portion);
        }
        return data;
    }

    // ATL 7.22 copies FLAC and MP4 pictures with a loop of its own; ID3v2 (MP3) takes them in one read
    [SkippableTheory]
    [InlineData("a.mp3", new[] { "-c:a", "libmp3lame", "-b:a", "192k" }, 4 * 1024)]
    [InlineData("a.mp3", new[] { "-c:a", "libmp3lame", "-b:a", "192k" }, 64 * 1024)]
    public async Task Portions_AtlAlone_CutsTheMp3Picture(string fileName, string[] args, int portion)
    {
        Ffmpeg.SkipUnlessInstalled();
        var picture = LargePicture();
        var path = await WithPicture(fileName, picture, args);

        using var stream = new PortionStream(path, portion);
        var track = new ATL.Track(stream, Path.GetExtension(path));

        var read = track.EmbeddedPictures.FirstOrDefault()?.PictureData ?? [];
        Assert.True(read.Length < picture.Length || !read.SequenceEqual(picture),
            "ATL read the whole picture through portions; the test no longer shows the cause");
    }

    [SkippableTheory]
    [MemberData(nameof(Formats))]
    public async Task Portions_AtlFile_ReadsThePictureWhole(string fileName, string[] args, int portion)
    {
        Ffmpeg.SkipUnlessInstalled();
        var picture = LargePicture();
        var path = await WithPicture(fileName, picture, args);

        var track = AtlFile.Read(path, new WholeReadFile(path, p => new PortionStream(p, portion)));

        Assert.Equal(path, track.Path);
        Assert.Equal("Whole", track.Title);
        Assert.True(track.DurationMs > 1000, $"duration {track.DurationMs}");
        var read = AlbumArtworkSource.Picture(track);
        Assert.NotNull(read);
        Assert.Equal(picture, read.PictureData);
    }

    /// <summary>Everything Coral reads from a file, for comparing two reads.</summary>
    private record Read(
        string Path, string? Title, string? Artist, string? Album, string? AlbumArtist, string? Genre, int? Track,
        int? TrackTotal, int? Disc, int? DiscTotal, int? Year, double DurationMs, int Bitrate, double SampleRate,
        int Format, string? Codec, KeyAndBpmTags Tags, string Pictures);

    private static Read ReadOf(ATL.Track t) => new(
        t.Path, t.Title, t.Artist, t.Album, t.AlbumArtist, t.Genre, t.TrackNumber, t.TrackTotal, t.DiscNumber,
        t.DiscTotal, t.Year, t.DurationMs, AtlFormat.Bitrate(t), t.SampleRate, t.AudioFormat.ID, AtlCodec.From(t),
        MusicalKeys.ReadTags(t),
        string.Join(",", t.EmbeddedPictures.Select(p => $"{p.PicType}:{p.PictureData?.Length}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(p.PictureData ?? []))}")));

    private static void AssertSameAsAtl(string path)
    {
        var expected = ReadOf(new ATL.Track(path));
        // Reads the pictures too, which opens the file again: this Read closes it after them
        var actual = AtlFile.Read(path, ReadOf);
        Assert.Equal(expected, actual);
    }

    /// <summary>ATL never came back from this file, and no scan after it ran.</summary>
    [Fact]
    public async Task Read_AudioWithoutASize_FailsAndDoesNotHang()
    {
        var path = await Make("no-size.m4a", "-c:a", "aac", "-movflags", "+faststart");
        var bytes = File.ReadAllBytes(path);
        var mdat = bytes.AsSpan().IndexOf("mdat"u8);
        bytes.AsSpan(mdat - 4, 4).Clear();
        File.WriteAllBytes(path, bytes);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Task.Run(() => AtlFile.Read(path)).WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Read_TestLibrary_SameAsAtl()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Content"), "*", SearchOption.AllDirectories)
            .Where(DirectoryScanner.IsAudioPath)
            .ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
            AssertSameAsAtl(file);
    }

    [SkippableTheory]
    [InlineData("a.flac", new[] { "-c:a", "flac" })]
    [InlineData("a.mp3", new[] { "-c:a", "libmp3lame", "-b:a", "192k" })]
    [InlineData("a.mp2", new[] { "-c:a", "mp2", "-b:a", "192k" })]
    [InlineData("a.m4a", new[] { "-c:a", "aac", "-b:a", "128k" })]
    [InlineData("b.m4a", new[] { "-c:a", "alac" })]
    [InlineData("a.wav", new[] { "-c:a", "pcm_s16le" })]
    [InlineData("a.aiff", new[] { "-c:a", "pcm_s16be", "-f", "aiff" })]
    [InlineData("a.aif", new[] { "-c:a", "pcm_s16be", "-f", "aiff" })]
    [InlineData("a.ogg", new[] { "-c:a", "vorbis", "-strict", "-2", "-ac", "2" })]
    [InlineData("a.opus", new[] { "-c:a", "libopus", "-b:a", "96k" })]
    [InlineData("a.wv", new[] { "-c:a", "wavpack" })]
    [InlineData("a.wma", new[] { "-c:a", "wmav2", "-b:a", "192k" })]
    // Content that doesn't fit the extension: ATL then reads the content to find the format
    [InlineData("flac-named.mp3", new[] { "-c:a", "flac", "-f", "flac" })]
    [InlineData("flac-named.alac", new[] { "-c:a", "flac", "-f", "flac" })]
    [InlineData("flac-named.dsf", new[] { "-c:a", "flac", "-f", "flac" })]
    public async Task Read_EachFormat_SameAsAtl(string fileName, string[] args)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await WithPicture(fileName, LargePicture(), args);
        AssertSameAsAtl(path);
    }

    [SkippableTheory]
    [InlineData("a.dsf")]
    [InlineData("a.dff")]
    public void Read_Dsd_SameAsAtl(string fileName)
    {
        var path = Path.Combine(_directory, fileName);
        DsfFile.Write(path, seconds: 1);
        AssertSameAsAtl(path);
    }

    [Theory]
    [InlineData("junk.mp3")]
    [InlineData("junk.flac")]
    [InlineData("junk.dsf")]
    public void Read_NotAudio_SameAsAtl(string fileName)
    {
        var path = Path.Combine(_directory, fileName);
        var junk = new byte[50_000];
        new Random(470).NextBytes(junk);
        File.WriteAllBytes(path, junk);
        AssertSameAsAtl(path);
    }

    [Fact]
    public void Read_MissingFile_EmptyTrack_AsAtl()
    {
        var path = Path.Combine(_directory, "gone.flac");
        var expected = new ATL.Track(path);

        var actual = AtlFile.Read(path);

        Assert.Equal(path, actual.Path);
        Assert.Equal(expected.Title, actual.Title);
        Assert.Equal(expected.DurationMs, actual.DurationMs);
        Assert.Equal(expected.AudioFormat.ID, actual.AudioFormat.ID);
        // ATL itself throws here for a missing file; AtlFile does the same
        Assert.Equal(Record.Exception(() => expected.EmbeddedPictures)?.GetType(),
            Record.Exception(() => actual.EmbeddedPictures)?.GetType());
    }

    [SkippableFact]
    public async Task Read_LeavesNoFileOpen_AlsoAfterThePictures()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await WithPicture("open.flac", LargePicture(), "-c:a", "flac");

        var track = AtlFile.Read(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }

        Assert.NotNull(AlbumArtworkSource.Picture(track));
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
    }
}
