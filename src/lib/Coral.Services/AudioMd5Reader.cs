namespace Coral.Services;

/// <summary>
/// Reads the audio MD5 of FLAC files without holding up the server when a drive is slow or doesn't answer. Opening a
/// file has no async form, so each read has a thread of its own, outside the thread pool the requests run on. At most
/// <paramref name="maxReads"/> run at once, so a dead network drive can't collect threads. Registered as a singleton.
/// </summary>
/// <param name="read">Reads one file. It may block.</param>
/// <param name="limit">How long one request waits, its wait for a free read included.</param>
public class AudioMd5Reader(Func<string, string?> read, TimeSpan limit, int maxReads)
{
    private readonly SemaphoreSlim _reads = new(maxReads);

    public AudioMd5Reader() : this(FlacHeader.ReadAudioMd5, TimeSpan.FromSeconds(2), 4)
    {
    }

    /// <summary>The file's audio MD5, or null when it has none or the drive takes too long.</summary>
    public async Task<string?> Read(string path, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        try
        {
            await _reads.WaitAsync(timeout.Token);
            var reading = Task.Factory.StartNew(() => ReadAndRelease(path), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            return await reading.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>A read nobody waits for any more keeps its place until the drive answers.</summary>
    private string? ReadAndRelease(string path)
    {
        try
        {
            return read(path);
        }
        finally
        {
            _reads.Release();
        }
    }
}
