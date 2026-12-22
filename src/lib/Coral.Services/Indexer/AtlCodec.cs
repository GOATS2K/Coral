using ATL;
using ATL.AudioData;

namespace Coral.Services.Indexer;

/// <summary>
/// The codec token (as DeliveryResolver uses it) for what ATL read during a scan, when ATL's answer is unambiguous.
/// Null otherwise: delivery then asks ffprobe once and stores the answer.
/// Based on ATL 7.22's readers:
/// - MP4 names its codec from the sample entry and the esds object type: ALAC, FLAC, OPUS, AAC-LC/AAC Main/…, MP3, or MP4A when unknown.
/// - WAV names its format tag: "Windows PCM" for PCM; WAVE_FORMAT_EXTENSIBLE (common for 24-bit) is "Unknown".
/// - AIFF reports a lossless codec family only for uncompressed (NONE) and little-endian (sowt) PCM.
/// - Ogg names its stream: Vorbis, Opus, Speex, FLAC.
/// - MPEG audio appends its first frame's layer to the container name ("MPEG-1 Audio (Layer III)"): Layer III is
///   MP3; Layers I and II (MP1, MP2) are left to ffprobe.
/// - WavPack, Monkey's Audio and DSD (DSF, DFF) each have a container of their own.
/// - WMA has one name for its lossy and lossless codecs, so it is left to ffprobe.
/// </summary>
public static class AtlCodec
{
    public static string? From(Track track)
    {
        var format = track.AudioFormat;
        if (format == null)
        {
            return null;
        }

        var codec = format.DataFormat.ShortName.ToUpperInvariant();
        return format.ContainerId switch
        {
            AudioDataIOFactory.CID_FLAC => "flac",
            AudioDataIOFactory.CID_WAVPACK => "wavpack",
            AudioDataIOFactory.CID_APE => "ape",
            AudioDataIOFactory.CID_DSF or AudioDataIOFactory.CID_DFF => "dsd",
            AudioDataIOFactory.CID_MPEG when format.ContainerName.EndsWith("(Layer III)", StringComparison.Ordinal) => "mp3",
            AudioDataIOFactory.CID_WAV when codec == "WINDOWS PCM" => "pcm",
            AudioDataIOFactory.CID_AIFF when track.CodecFamily == AudioDataIOFactory.CF_LOSSLESS => "pcm",
            AudioDataIOFactory.CID_MP4 => codec switch
            {
                "ALAC" => "alac",
                "FLAC" => "flac",
                "OPUS" => "opus",
                "MP3" => "mp3",
                _ when codec.StartsWith("AAC") => "aac",
                _ => null,
            },
            AudioDataIOFactory.CID_OGG => codec switch
            {
                "VORBIS" => "vorbis",
                "OPUS" => "opus",
                "FLAC" => "flac",
                _ => null,
            },
            _ => null,
        };
    }
}
