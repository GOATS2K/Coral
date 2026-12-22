using CliWrap;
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
/// to stdout and FFmpeg segments it. FFmpeg's encoder takes over for the sources qaac can't read on its own.
/// </summary>
[EncoderFrontend(nameof(Qaac), OutputFormat.AAC, Platform.Windows)]
public class Qaac : IEncoder
{
    private static readonly HashSet<string> UnreadableCodecs = ["wavpack", "ape", "dsd", "wmalossless"];

    public string ExecutableName => "qaac";

    public string FileExtension(TranscodingJobRequest request) => "m4a";

    public bool EnsureEncoderExists() => CommonEncoderMethods.CheckEncoderExists(ExecutableName);

    public void ConfigureCommands(TranscodingJob job)
    {
        var request = job.Request;
        if (UnreadableCodecs.Contains(request.SourceCodec))
        {
            new FfmpegAac().ConfigureCommands(job);
            return;
        }

        var args = new List<string>
        {
            request.SourceTrack.AudioFile.FilePath,
            "-c", $"{CommonEncoderMethods.RequireBitrate(request)}",
        };

        if (request.Output == TranscodeOutput.Hls)
        {
            args.AddRange(["--adts", "-o", "-"]);
            job.PipeCommand = CommonEncoderMethods.HlsSegmenterFromStdin(job);
        }
        else
        {
            args.AddRange(["-o", job.OutputFile]);
        }

        job.TranscodingCommand = Cli.Wrap(ExecutableName)
            .WithWorkingDirectory(job.OutputDirectory)
            .WithArguments(args);
    }
}
