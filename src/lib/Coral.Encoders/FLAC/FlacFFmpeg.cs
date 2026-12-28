using Coral.Dto.EncodingModels;

namespace Coral.Encoders.FLAC;

[EncoderFrontend(nameof(FlacFFmpeg), OutputFormat.FLAC, Platform.Windows, Platform.Linux, Platform.MacOS)]
public class FlacFFmpeg : FfmpegEncoder
{
    public override string FileExtension(TranscodingJobRequest request) => "flac";

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request) => 
        ["-c:a", "flac", .. CommonEncoderMethods.BitDepth(request, "s16", "s32")];
}
