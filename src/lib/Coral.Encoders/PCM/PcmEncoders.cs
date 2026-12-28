using Coral.Dto.EncodingModels;

namespace Coral.Encoders.PCM;

[EncoderFrontend(nameof(AiffFFmpeg), OutputFormat.AIFF, Platform.Windows, Platform.Linux, Platform.MacOS)]
public class AiffFFmpeg : FfmpegEncoder
{
    public override string FileExtension(TranscodingJobRequest request) => "aiff";

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request) =>
        ["-c:a", $"pcm_s{request.Conversion?.Bits ?? 16}be", "-write_id3v2", "1", "-id3v2_version", $"{request.Conversion?.Id3 ?? 3}"];
}

[EncoderFrontend(nameof(WavFFmpeg), OutputFormat.WAV, Platform.Windows, Platform.Linux, Platform.MacOS)]
public class WavFFmpeg : FfmpegEncoder
{
    public override string FileExtension(TranscodingJobRequest request) => "wav";

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request) => ["-c:a", $"pcm_s{request.Conversion?.Bits ?? 16}le"];
}
