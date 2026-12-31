using System.Collections.Concurrent;
using Coral.Services.Delivery;
using Coral.Services.Helpers;

namespace Coral.Services.Sharing;

/// <summary>
/// The codec of an audio file, asked of the file itself. ffprobe is a process of its own, and many visitors can start one
/// track together: each version of a file is read once, and those who come meanwhile wait for the same read.
/// </summary>
/// <param name="read">For tests: reads the codec of the file at a path.</param>
public class FileCodecs(Func<string, Task<string?>>? read = null)
{
    /// <summary>A replaced file has another time or size, so it is read again.</summary>
    private record FileVersion(string Path, DateTime WrittenAt, long Size);

    private readonly ConcurrentDictionary<FileVersion, Task<string?>> _codecs = new();
    private readonly Func<string, Task<string?>> _read = read ?? Probe;

    /// <summary>The codec as a token (flac, aac…). Null when the file can't be read now. That isn't remembered.</summary>
    public async Task<string?> Of(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
            return null;
        var version = new FileVersion(path, file.LastWriteTimeUtc, file.Length);
        var mine = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var codec = _codecs.GetOrAdd(version, mine.Task);
        if (codec != mine.Task)
            return await codec;

        string? result = null;
        try
        {
            result = await _read(path);
        }
        finally
        {
            if (result == null)
                _codecs.TryRemove(version, out _);
            mine.SetResult(result);
        }
        return result;
    }

    private static async Task<string?> Probe(string path) =>
        (await Ffprobe.GetAudioMetadata(path))?.Streams.FirstOrDefault(s => s.CodecType == "audio")?.CodecName is { Length: > 0 } name
            ? DeliveryResolver.NormalizeCodec(name) : null;
}
