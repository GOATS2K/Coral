namespace Coral.Dto.Models;

/// <summary>
/// Where and how to play a track.
/// </summary>
public record StreamDto
{
    /// <summary>The HLS playlist or file to play.</summary>
    public required string Link { get; init; }

    /// <summary>hls:fmp4, hls:ts or original.</summary>
    public required string Delivery { get; init; }

    /// <summary>The container the audio arrives in: fmp4 or mpegts for HLS; the file type (flac, m4a, mp3, wav…) otherwise.</summary>
    public required string Container { get; init; }

    /// <summary>The codec the client receives: flac, alac, pcm, aac, mp3, opus or vorbis.</summary>
    public required string Codec { get; init; }

    /// <summary>The codec stored on the server.</summary>
    public required string SourceCodec { get; init; }

    /// <summary>The AAC bitrate in kbps when the server encodes AAC; null otherwise.</summary>
    public int? Bitrate { get; init; }

    /// <summary>Whether the server re-encodes the audio (PCM to FLAC, lossless to AAC…).</summary>
    public required bool Transcoded { get; init; }

    /// <summary>Where the stream begins, in seconds of the track: the start asked for, or 0 when it has the whole track.</summary>
    public int Start { get; init; }

    /// <summary>The server job producing the HLS stream or file, when there is one. See /api/transcodes/{id}.</summary>
    public Guid? TranscodeId { get; init; }
}
