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
/// <param name="ForSharedAlbum">A file made in advance for a shared album (SharedAudioPreparer), apart from those of
/// downloads: it is deleted when no link needs it.</param>
/// <param name="Conversion">Set for Convert, whose file is made once and never kept.</param>
public record TranscodingJobRequest(
    Track SourceTrack,
    string SourceCodec,
    OutputFormat Format,
    TranscodeOutput Output,
    HlsSegmentType SegmentType = HlsSegmentType.Fmp4,
    int? Bitrate = null,
    int Start = 0,
    Conversion? Conversion = null,
    bool ForSharedAlbum = false);

/// <summary>What only Convert sets. The audio comes out bare: Coral writes the tags and the cover itself.</summary>
/// <param name="Id">The conversion's own id: no two share a job.</param>
/// <param name="Vbr">MP3: the VBR level (0 is V0). Null: the request's bitrate.</param>
/// <param name="Bits">Lossless formats: 16 or 24.</param>
/// <param name="Id3">MP3 and AIFF: 3 for ID3v2.3, 4 for ID3v2.4.</param>
public record Conversion(Guid Id, int? Vbr, int Bits, int Id3);
