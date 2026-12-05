using Coral.Dto.EncodingModels;

namespace Coral.Encoders.Remux;

/// <summary>Copies the audio stream into a new container without re-encoding it.</summary>
[EncoderFrontend(nameof(RemuxFFmpeg), OutputFormat.Remux, Platform.Windows, Platform.Linux, Platform.MacOS)]
public class RemuxFFmpeg : FfmpegEncoder
{
    public override string FileExtension(TranscodingJobRequest request) =>
        Path.GetExtension(request.SourceTrack.AudioFile.FilePath).TrimStart('.').ToLowerInvariant();

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request)
    {
        yield return "-c:a";
        yield return "copy";

        // A raw ADTS AAC file needs its headers converted for MP4. MPEG-TS carries ADTS as is.
        var isAdtsFile = request.SourceCodec == "aac"
            && Path.GetExtension(request.SourceTrack.AudioFile.FilePath).Equals(".aac", StringComparison.OrdinalIgnoreCase);
        if (isAdtsFile && !(request.Output == TranscodeOutput.Hls && request.SegmentType == HlsSegmentType.Ts))
        {
            yield return "-bsf:a";
            yield return "aac_adtstoasc";
        }
    }
}
