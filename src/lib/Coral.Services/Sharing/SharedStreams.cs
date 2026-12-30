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
    private record Stream(string LinkToken, Guid JobId);

    private readonly ConcurrentDictionary<Guid, Stream> _streams = new();

    public Guid Add(string linkToken, Guid jobId)
    {
        var key = SharedKeys.Of(linkToken, jobId);
        _streams[key] = new Stream(linkToken, jobId);
        return key;
    }

    /// <summary>Null when this link has no such stream, or Coral started again since.</summary>
    public Guid? JobOf(string linkToken, Guid key) =>
        _streams.TryGetValue(key, out var stream) && stream.LinkToken == linkToken ? stream.JobId : null;
}
