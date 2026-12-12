using System.Threading.Channels;

namespace Coral.Services;

/// <summary>
/// Warms audio files into the OS page cache one file at a time in large sequential reads so concurrent
/// <c>ffmpeg</c> workers do not thrash spinning disks with interleaved seeks.
/// </summary>
public static class SequentialFilePrefetcher
{
    public const int DefaultBufferBytes = 4 * 1024 * 1024;
    public const int DefaultAhead = 2;

    /// <summary>Allocates a reusable read buffer for <see cref="WarmFile"/>.</summary>
    public static byte[] CreateBuffer() => new byte[DefaultBufferBytes];

    /// <summary>
    /// Reads <paramref name="path"/> sequentially into the OS page cache.
    /// Deliberately omits <see cref="FileOptions.SequentialScan"/> because on Windows it hints the cache
    /// manager to evict pages immediately after the read, forcing <c>ffmpeg</c> to seek back to disk.
    /// </summary>
    public static void WarmFile(string path, byte[] buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.None);
            while (fs.Read(buffer, 0, buffer.Length) > 0)
                cancellationToken.ThrowIfCancellationRequested();
        }
        catch (IOException)
        {
            // Missing or unreadable files are surfaced by the inference worker's normal error path.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Starts a single reader task that warms each item's file into the OS page cache and publishes the item
    /// to a bounded channel of <paramref name="ahead"/> slots.
    /// </summary>
    public static ChannelReader<T> Start<T>(
        IEnumerable<T> items,
        Func<T, string> getPath,
        int ahead = DefaultAhead,
        CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateBounded<T>(new BoundedChannelOptions(Math.Max(1, ahead))
        {
            SingleWriter = true,
            SingleReader = false,
            FullMode = BoundedChannelFullMode.Wait,
        });

        _ = Task.Run(async () =>
        {
            var buffer = CreateBuffer();
            try
            {
                foreach (var item in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    WarmFile(getPath(item), buffer, cancellationToken);
                    await channel.Writer.WriteAsync(item, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                channel.Writer.TryComplete(ex);
                return;
            }

            channel.Writer.TryComplete();
        }, cancellationToken);

        return channel.Reader;
    }
}
