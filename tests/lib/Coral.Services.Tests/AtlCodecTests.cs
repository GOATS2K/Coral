using CliWrap;
using CliWrap.Buffered;
using Coral.Services.Delivery;
using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// Makes one file per format with FFmpeg and checks that what ATL reports maps to the codec ffprobe sees,
/// or to nothing (then delivery asks ffprobe).
/// </summary>
public class AtlCodecTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"coral-atl-codec-{Guid.NewGuid()}");
    private readonly string _flacSource = Path.Combine(AppContext.BaseDirectory, "Content",
        "Mars - Who Discovered Me - 2023 - FLAC", "01 - Mars - Gallileo (feat. Copernicus) (NASA Remix).flac");

    public AtlCodecTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private async Task<string> Make(string fileName, params string[] args)
    {
        var path = Path.Combine(_directory, fileName);
        await Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", _flacSource, "-map", "0:a:0", "-t", "5", .. args, "-y", path])
            .ExecuteAsync();
        return path;
    }

    private static async Task<string> Ffprobe(string path)
    {
        var result = await Cli.Wrap("ffprobe")
            .WithArguments(["-v", "error", "-select_streams", "a:0", "-show_entries", "stream=codec_name", "-of", "csv=p=0", path])
            .ExecuteBufferedAsync();
        return DeliveryResolver.NormalizeCodec(result.StandardOutput.Trim());
    }

    [SkippableTheory]
    [InlineData("a.flac", "flac", new[] { "-c:a", "flac" })]
    [InlineData("a.mp3", "mp3", new[] { "-c:a", "libmp3lame", "-b:a", "192k" })]
    [InlineData("c.mp3", "mp3", new[] { "-c:a", "libmp3lame", "-b:a", "64k", "-ar", "22050" })]
    [InlineData("a.m4a", "alac", new[] { "-c:a", "alac" })]
    [InlineData("b.m4a", "aac", new[] { "-c:a", "aac", "-b:a", "128k" })]
    [InlineData("a.wav", "pcm", new[] { "-c:a", "pcm_s16le" })]
    [InlineData("a.aiff", "pcm", new[] { "-c:a", "pcm_s16be" })]
    [InlineData("a.opus", "opus", new[] { "-c:a", "libopus", "-b:a", "96k" })]
    [InlineData("a.wv", "wavpack", new[] { "-c:a", "wavpack" })]
    [InlineData("a.ogg", "vorbis", new[] { "-c:a", "vorbis", "-strict", "-2", "-ac", "2" })]
    public async Task From_UnambiguousFormat_MatchesFfprobe(string fileName, string expected, string[] args)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(fileName, args);

        Assert.Equal(expected, await Ffprobe(path));
        Assert.Equal(expected, AtlCodec.From(new ATL.Track(path)));
    }

    [SkippableFact]
    public async Task From_Dsd_MatchesFfprobe()
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = Path.Combine(_directory, "a.dsf");
        DsfFile.Write(path, seconds: 1);

        Assert.Equal("dsd", await Ffprobe(path));
        Assert.Equal("dsd", AtlCodec.From(new ATL.Track(path)));
    }

    [SkippableTheory]
    [InlineData("b.wav", new[] { "-c:a", "pcm_s24le" })]
    [InlineData("a.wma", new[] { "-c:a", "wmav2", "-b:a", "192k" })]
    [InlineData("a.mp2", new[] { "-c:a", "mp2", "-b:a", "192k" })]
    public async Task From_OtherFormats_IsUnknownOrMatchesFfprobe(string fileName, string[] args)
    {
        Ffmpeg.SkipUnlessInstalled();
        var path = await Make(fileName, args);

        var atl = AtlCodec.From(new ATL.Track(path));

        Assert.NotEqual("mp3", atl);   // MP2 in an MPEG stream isn't MP3
        if (atl != null)
        {
            Assert.Equal(await Ffprobe(path), atl);
        }
    }
}
