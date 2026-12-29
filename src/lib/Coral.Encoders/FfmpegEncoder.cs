using CliWrap;
using Coral.Configuration;
using Coral.Dto.EncodingModels;
using Coral.Encoders.EncodingModels;

namespace Coral.Encoders;

/// <summary>
/// An encoder that runs FFmpeg with a given audio codec. FFmpeg writes HLS and files itself.
/// </summary>
public abstract class FfmpegEncoder : IEncoder
{
    public string ExecutableName => "ffmpeg";

    public abstract string FileExtension(TranscodingJobRequest request);

    /// <summary>The audio codec arguments, e.g. -c:a flac.</summary>
    protected abstract IEnumerable<string> CodecArguments(TranscodingJobRequest request);

    public virtual bool EnsureEncoderExists() => CommonEncoderMethods.CheckEncoderExists(ExecutableName);

    public void ConfigureCommands(TranscodingJob job)
    {
        var request = job.Request;
        List<string> args =
        [
            "-hide_banner",
            "-loglevel", "error",
            .. FfmpegInput.AudioFilesOnly,
            .. CommonEncoderMethods.Source(request),
            "-map", "0:a:0", // audio only: drop embedded artwork
        ];
        args.AddRange(CodecArguments(request));

        if (request.Conversion != null)
        {
            args.AddRange(["-map_metadata", "-1", "-map_chapters", "-1"]);
        }

        // FFmpeg decodes DSD at 352.8 kHz or more, too much to stream; what is above 40 kHz is DSD's own noise
        if (request.SourceCodec == "dsd")
        {
            args.AddRange(["-ar", request.Format is OutputFormat.AAC or OutputFormat.MP3 ? "44100" : "88200"]);
        }
        else if (request.Format == OutputFormat.AAC)
        {
            args.AddRange(CommonEncoderMethods.AacSampleRate(request));
        }

        if (request.Output == TranscodeOutput.Hls)
        {
            args.AddRange(CommonEncoderMethods.HlsArguments(request.SegmentType));
        }
        else
        {
            args.Add("-y");
        }
        args.Add(job.OutputFile);

        // Relative output paths with the working directory set, so playlist URLs are relative
        job.TranscodingCommand = Cli.Wrap(ExecutableName)
            .WithWorkingDirectory(job.OutputDirectory)
            .WithArguments(args);
    }
}
