using Coral.Dto.EncodingModels;

namespace Coral.Encoders.ALAC;

/// <summary>
/// ALAC through FFmpeg's own encoder, which keeps every sample.
/// Not AudioToolbox (alac_at): with FFmpeg 8.1 on macOS it pads the track to whole 4096-sample frames
/// and writes a last frame that doesn't decode, so the output isn't sample-identical.
/// </summary>
[EncoderFrontend(nameof(AlacFFmpeg), OutputFormat.ALAC, Platform.Windows, Platform.Linux, Platform.MacOS)]
public class AlacFFmpeg : FfmpegEncoder
{
    public override string FileExtension(TranscodingJobRequest request) => "m4a";

    protected override IEnumerable<string> CodecArguments(TranscodingJobRequest request) => 
        ["-c:a", "alac", .. CommonEncoderMethods.BitDepth(request, "s16p", "s32p")];
}
