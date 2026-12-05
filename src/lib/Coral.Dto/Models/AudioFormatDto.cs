namespace Coral.Dto.Models;

/// <summary>The stored file's audio format.</summary>
public record AudioFormatDto
{
    /// <summary>
    /// The codec as a token: flac, alac, pcm, aac, mp3, opus, vorbis…
    /// Null while unknown: the server fills it in the background after an upgrade, or on first play.
    /// </summary>
    public string? Codec { get; init; }

    /// <summary>Bits per sample. Null for lossy codecs, which have none.</summary>
    public int? BitDepth { get; init; }

    /// <summary>Samples per second, e.g. 44100.</summary>
    public int SampleRate { get; init; }

    /// <summary>Average bitrate in kbit/s.</summary>
    public int Bitrate { get; init; }

    public int? Channels { get; init; }
}
