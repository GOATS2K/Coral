using System.Diagnostics;
using Coral.Dto.EncodingModels;

namespace Coral.Encoders.MP3;

/// <summary>MP3 through LAME, which Coral's own FFmpeg has. One from PATH may lack it.</summary>
[EncoderFrontend(nameof(Mp3FFmpeg), OutputFormat.MP3, Platform.Windows, Platform.Linux, Platform.MacOS)]
public class Mp3FFmpeg : FfmpegEncoder
{
    private static readonly Lazy<bool> HasLame = new(() =>
    {
        using var ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg", ["-hide_banner", "-h", "encoder=libmp3lame"])
            { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true })!;
        ffmpeg.ErrorDataReceived += (_, _) => { };
        ffmpeg.BeginErrorReadLine();
        return ffmpeg.StandardOutput.ReadToEnd().Contains("Encoder libmp3lame");
    });

    public override bool EnsureEncoderExists() => base.EnsureEncoderExists() && HasLame.Value;

    public override string FileExtension(TranscodingJobRequest request) => "mp3";

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request) =>
    [
        "-c:a", "libmp3lame",
        .. request.Conversion?.Vbr is { } level ? ["-q:a", $"{level}"] : new[] { "-b:a", $"{CommonEncoderMethods.RequireBitrate(request)}k" },
        "-id3v2_version", $"{request.Conversion?.Id3 ?? 3}",
    ];
}
