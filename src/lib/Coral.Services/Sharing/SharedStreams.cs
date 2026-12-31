using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Coral.Services.Sharing;

/// <summary>
/// What a visitor gets in place of Coral's own ids. The addresses for apps (/api/artwork, /api/stream/hls) answer
/// without a sign-in, so a visitor who knew a real id could go on after the link is disabled.
/// </summary>
public static class SharedKeys
{
    /// <summary>The same each time for one link, and of no use with another.</summary>
    public static Guid Of(string linkToken, Guid id) =>
        new(HMACSHA256.HashData(Encoding.UTF8.GetBytes(linkToken), id.ToByteArray()).AsSpan(0, 16));
}

/// <summary>The transcode behind each stream a link gave out. In memory, as the transcodes are.</summary>
public class SharedStreams
{
    private record Stream(string LinkToken, Guid JobId, bool Lossless);

    private readonly ConcurrentDictionary<Guid, Stream> _streams = new();

    /// <param name="lossless">Its audio is lossless: it stops when the link's downloads are turned off.</param>
    public Guid Add(string linkToken, Guid jobId, bool lossless)
    {
        var key = SharedKeys.Of(linkToken, jobId);
        _streams[key] = new Stream(linkToken, jobId, lossless);
        return key;
    }

    /// <summary>Null when this link has no such stream, or Coral started again since.</summary>
    public Guid? JobOf(string linkToken, Guid key, bool lossless) =>
        _streams.TryGetValue(key, out var stream) && stream.LinkToken == linkToken && (lossless || !stream.Lossless) ? stream.JobId : null;
}
