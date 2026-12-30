using CliWrap;
using Coral.Configuration;
using Coral.Database.Models;
using Coral.Dto.EncodingModels;
using Coral.Encoders.EncodingModels;

namespace Coral.Encoders.AAC;

/// <summary>AAC through AudioToolbox, Apple's encoder.</summary>
[EncoderFrontend(nameof(FfmpegForMacOS), OutputFormat.AAC, Platform.MacOS)]
public class FfmpegForMacOS : FfmpegEncoder
{
    public override string FileExtension(TranscodingJobRequest request) => "m4a";

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request) =>
        ["-c:a", "aac_at", "-b:a", $"{CommonEncoderMethods.RequireBitrate(request)}k"];
}

/// <summary>
/// AAC through FFmpeg's own encoder: on Linux, where neither AudioToolbox nor qaac exists, and on Windows when qaac
/// isn't installed.
/// </summary>
[EncoderFrontend(nameof(FfmpegAac), OutputFormat.AAC, Platform.Linux, Platform.Windows, Fallback = true)]
public class FfmpegAac : FfmpegEncoder
{
    public override string FileExtension(TranscodingJobRequest request) => "m4a";

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request) =>
        ["-c:a", "aac", "-b:a", $"{CommonEncoderMethods.RequireBitrate(request)}k"];
}

/// <summary>
/// AAC through qaac (Apple's encoder on Windows). qaac can't write HLS, so for HLS it writes ADTS
/// to stdout and FFmpeg segments it. FFmpeg also reads the source: on its own, qaac needs a separate DLL for FLAC and
/// can't read many other formats.
/// </summary>
[EncoderFrontend(nameof(Qaac), OutputFormat.AAC, Platform.Windows)]
public class Qaac : IEncoder
{
    public string ExecutableName => "qaac";

    public string FileExtension(TranscodingJobRequest request) => "m4a";

    public bool EnsureEncoderExists() => CommonEncoderMethods.CheckEncoderExists(ExecutableName);

    public void ConfigureCommands(TranscodingJob job)
    {
        var request = job.Request;
        // FFmpeg's encoder lowers DSD's very high sample rate itself.
        if (request.SourceCodec == "dsd")
        {
            new FfmpegAac().ConfigureCommands(job);
            return;
        }

        var args = new List<string>
        {
            "-", "--ignorelength", // the length isn't known yet while FFmpeg still decodes
            "-c", $"{CommonEncoderMethods.RequireBitrate(request)}",
        };

        if (request.Output == TranscodeOutput.Hls)
        {
            args.AddRange(["--adts", "-o", "-"]);
            job.PipeCommand = CommonEncoderMethods.HlsSegmenterFromStdin(job);
        }
        else
        {
            args.AddRange([.. request.Conversion == null ? Tags(request.SourceTrack) : [], "-o", job.OutputFile]);
        }

        job.TranscodingCommand = DecodedByFfmpeg(request) | Cli.Wrap(ExecutableName)
            .WithWorkingDirectory(job.OutputDirectory)
            .WithArguments(args);
    }

    /// <summary>The file's tags: qaac doesn't get the source's own through a pipe.</summary>
    private static IEnumerable<string> Tags(Track track)
    {
        yield return "--title";
        yield return track.Title;
        if (track.ArtistTag is { Length: > 0 } artist)
        {
            yield return "--artist";
            yield return artist;
        }
        // Loaded for downloads; a file that is only played doesn't need it.
        if (track.Album is { Name.Length: > 0 } album)
        {
            yield return "--album";
            yield return album.Name;
        }
        if (track.TrackNumber is > 0 and var number)
        {
            yield return "--track";
            yield return $"{number}";
        }
    }

    /// <summary>The source as WAV on stdout. 32-bit float keeps every bit of 16 and 24-bit music.</summary>
    private static Command DecodedByFfmpeg(TranscodingJobRequest request) => Cli.Wrap("ffmpeg").WithArguments(
    [
        "-hide_banner", "-loglevel", "error",
        .. FfmpegInput.AudioFilesOnly,
        .. CommonEncoderMethods.Source(request),
        "-map", "0:a:0", // audio only: drop embedded artwork
        .. CommonEncoderMethods.AacSampleRate(request),
        "-f", "wav", "-c:a", "pcm_f32le", "-",
    ]);
}
