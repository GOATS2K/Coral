using System.Diagnostics;
using CliWrap;
using Coral.Dto.EncodingModels;
using Coral.Encoders.EncodingModels;

namespace Coral.Encoders;

public static class CommonEncoderMethods
{
    /// <summary>
    /// Whether the program is next to the app or on PATH (or at the given path), found without starting it. Starting
    /// it threw a Win32Exception for a missing qaac on Windows, a 500 for every AAC stream there.
    /// </summary>
    public static bool CheckEncoderExists(string fileName) => FindProgram(fileName) != null;

    /// <summary>
    /// The file .NET starts for <paramref name="fileName"/>: the app's own folder first (a release has ffmpeg and
    /// ffprobe there), then PATH. That is CreateProcess's order on Windows, and Process's on Linux and macOS.
    /// </summary>
    public static string? FindProgram(string fileName) =>
        FindProgram(fileName, Path.GetDirectoryName(Environment.ProcessPath), Environment.GetEnvironmentVariable("PATH"));

    public static string? FindProgram(string fileName, string? appFolder, string? path)
    {
        if (Path.IsPathRooted(fileName))
            return File.Exists(fileName) ? fileName : null;

        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries).Prepend("")
            : [""];
        var directories = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => directory.Trim('"'));
        if (appFolder != null) directories = directories.Prepend(appFolder);
        return directories
            .SelectMany(directory => extensions.Select(extension => Path.Combine(directory, fileName + extension)))
            .FirstOrDefault(File.Exists);
    }

    public static int RequireBitrate(TranscodingJobRequest request) =>
        request.Bitrate ?? throw new ArgumentException($"{request.Format} needs a bitrate.");

    /// <summary>The bit depth a conversion asks for; streams and downloads keep the source's.</summary>
    /// <param name="s16">The encoder's own name for 16-bit samples.</param>
    /// <param name="s32">Its name for 32-bit ones, which hold the 24 bits.</param>
    public static string[] BitDepth(TranscodingJobRequest request, string s16, string s32) => request.Conversion?.Bits switch
    {
        null => [],
        16 => ["-sample_fmt", s16],
        _ => ["-sample_fmt", s32, "-bits_per_raw_sample", "24"],
    };

    /// <summary>
    /// FFmpeg arguments that keep AAC at 48 kHz or less (88.2 kHz becomes 44.1). More makes the file worse for its
    /// size, and Apple's encoder refuses it.
    /// </summary>
    public static string[] AacSampleRate(TranscodingJobRequest request) =>
        request.SourceTrack.AudioFile.AudioMetadata is { SampleRate: > 48000 and var rate }
            ? ["-ar", rate % 44100 == 0 ? "44100" : "48000"]
            : [];

    /// <summary>FFmpeg arguments that read the source from the request's start. It jumps there: an hour in takes no longer.</summary>
    public static string[] Source(TranscodingJobRequest request) =>
        [.. request.Start > 0 ? ["-ss", $"{request.Start}"] : Array.Empty<string>(), "-i", request.SourceTrack.AudioFile.FilePath];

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
