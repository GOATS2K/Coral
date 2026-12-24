namespace Coral.Configuration;

/// <summary>What ffmpeg and ffprobe may open. Every call that reads a file from the library has these arguments.</summary>
public static class FfmpegInput
{
    /// <summary>
    /// Goes before the input. A file named like a song can be a playlist that names web addresses, and ffmpeg would
    /// request them from the server's own network. -protocol_whitelist doesn't stop that: ffmpeg's DASH reader
    /// ignores it (7.1). So only audio formats are read. The names are ffmpeg's (ffmpeg -demuxers): "mov" is M4A and
    /// ALAC, "asf" WMA, "iff" DFF. Matroska, AAC and W64 are here for files with a wrong extension.
    /// </summary>
    public static readonly string[] AudioFilesOnly =
        ["-format_whitelist", "flac,mp3,wav,aiff,mov,ogg,wv,ape,asf,dsf,iff,matroska,aac,w64"];
}
