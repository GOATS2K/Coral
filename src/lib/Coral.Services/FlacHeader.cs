namespace Coral.Services;

/// <summary>Reads a FLAC file's STREAMINFO block, which is always the first one (RFC 9639, section 8.2).</summary>
public static class FlacHeader
{
    private const int Id3HeaderLength = 10;
    /// <summary>"fLaC", the block's 4-byte header, and STREAMINFO: 18 bytes, then the 16-byte MD5.</summary>
    private const int Length = 4 + 4 + 34;
    private const int Md5Start = 4 + 4 + 18;

    /// <summary>
    /// The MD5 of the uncompressed audio, as 32 capital hex digits. Null when the file isn't FLAC, the encoder wrote no
    /// MD5 (all zero), or the file can't be read. It blocks while the drive answers: use <see cref="AudioMd5Reader"/>.
    /// </summary>
    public static string? ReadAudioMd5(string path)
    {
        try
        {
            // No buffer: only the header is read. A tag editor may write to the file at the same time.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
            var header = new byte[Length];
            if (file.ReadAtLeast(header, Length, throwOnEndOfStream: false) < Length)
                return null;
            if (header.AsSpan().StartsWith("ID3"u8))
            {
                file.Position = Id3Length(header);
                if (file.ReadAtLeast(header, Length, throwOnEndOfStream: false) < Length)
                    return null;
            }

            var isStreamInfo = (header[4] & 0x7F) == 0;
            var md5 = header.AsSpan(Md5Start);
            return header.AsSpan().StartsWith("fLaC"u8) && isStreamInfo && md5.ContainsAnyExcept((byte)0)
                ? Convert.ToHexString(md5)
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The whole ID3v2 tag: its header and the size in it, which has 7 bits in each of 4 bytes.</summary>
    private static int Id3Length(byte[] header) =>
        Id3HeaderLength + ((header[6] & 0x7F) << 21 | (header[7] & 0x7F) << 14 | (header[8] & 0x7F) << 7 | (header[9] & 0x7F));
}
