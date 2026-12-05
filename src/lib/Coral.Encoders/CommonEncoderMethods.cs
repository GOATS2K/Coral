using System.Diagnostics;
using CliWrap;
using Coral.Dto.EncodingModels;
using Coral.Encoders.EncodingModels;

namespace Coral.Encoders;

public static class CommonEncoderMethods
{
    /// <summary>
    /// Whether the program is on PATH (or at the given path), found without starting it. Starting it threw a
    /// Win32Exception for a missing qaac on Windows, a 500 for every AAC stream there.
    /// </summary>
    public static bool CheckEncoderExists(string fileName)
    {
        if (Path.IsPathRooted(fileName))
            return File.Exists(fileName);

        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries).Prepend("")
            : [""];
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return directories.Any(directory => extensions.Any(extension =>
            File.Exists(Path.Combine(directory.Trim('"'), fileName + extension))));
    }

    public static int RequireBitrate(TranscodingJobRequest request) =>
        request.Bitrate ?? throw new ArgumentException($"{request.Format} needs a bitrate.");

    /// <summary>FFmpeg arguments that write an HLS playlist with the given segment type.</summary>
    public static string[] HlsArguments(HlsSegmentType segmentType)
    {
        string[] common = ["-f", "hls", "-hls_time", "5", "-hls_playlist_type", "event"];
        return segmentType switch
        {
            HlsSegmentType.Ts => [.. common, "-hls_segment_type", "mpegts"],
            _ => [.. common, "-hls_segment_type", "fmp4", "-hls_fmp4_init_filename", "init.mp4"],
        };
    }

    /// <summary>Segments an ADTS AAC stream read from stdin into the job's HLS playlist.</summary>
    public static Command HlsSegmenterFromStdin(TranscodingJob job)
    {
        var args = new List<string>
        {
            "-hide_banner",
            "-loglevel", "error",
            "-i", "-",
            "-c:a", "copy",
        };
        // fMP4 needs the ADTS headers turned into an AudioSpecificConfig; MPEG-TS carries ADTS as is.
        if (job.Request.SegmentType == HlsSegmentType.Fmp4)
        {
            args.AddRange(["-bsf:a", "aac_adtstoasc"]);
        }
        args.AddRange(HlsArguments(job.Request.SegmentType));
        args.Add(job.OutputFile);

        return Cli.Wrap("ffmpeg")
            .WithWorkingDirectory(job.OutputDirectory)
            .WithArguments(args);
    }
}
