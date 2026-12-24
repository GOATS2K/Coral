using Coral.Database.Models;

namespace Coral.Dto.EncodingModels;

public enum TranscodeOutput
{
    /// <summary>An HLS playlist and its segments.</summary>
    Hls,
    /// <summary>A single file, cached in the transcode directory.</summary>
    File
}

/// <summary>
/// Everything decided before a transcode starts: what to read, what to make, and how to deliver it.
/// </summary>
/// <param name="SourceTrack">The track to read. Its AudioFile must be loaded.</param>
/// <param name="SourceCodec">The source's codec token (flac, pcm, aac…).</param>
/// <param name="Format">The encoder to use: an encoding format, or Remux to copy the audio as is.</param>
/// <param name="Output">HLS or a single file.</param>
/// <param name="SegmentType">HLS only: fMP4 or MPEG-TS segments.</param>
/// <param name="Bitrate">The bitrate in kbps for lossy formats; null for lossless formats and Remux.</param>
/// <param name="Start">Where the output begins, in seconds of the track.</param>
public record TranscodingJobRequest(
    Track SourceTrack,
    string SourceCodec,
    OutputFormat Format,
    TranscodeOutput Output,
    HlsSegmentType SegmentType = HlsSegmentType.Fmp4,
    int? Bitrate = null,
    int Start = 0);
