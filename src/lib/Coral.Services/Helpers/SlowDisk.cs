namespace Coral.Services.Helpers;

/// <summary>
/// For reading files and folders of a music library. The system can't be told to give up on a read, and a network drive or
/// a disk that wakes up can take many seconds to answer, or never do.
/// </summary>
public static class SlowDisk
{
    /// <summary>
    /// Runs <paramref name="read"/> on another thread and waits for it, until <paramref name="cancellationToken"/> is
    /// cancelled: then the read is left to itself and its result is lost. So it may only read: no database, and nothing
    /// that is used afterwards.
    /// </summary>
    public static async Task<T> Read<T>(Func<Task<T>> read, CancellationToken cancellationToken)
    {
        var reading = Task.Run(read, cancellationToken);
        try
        {
            return await reading.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (!reading.IsCompleted)
        {
            // It may still fail later, with nobody there to hear it.
            _ = reading.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            throw;
        }
    }

    /// <inheritdoc cref="Read{T}(Func{Task{T}}, CancellationToken)"/>
    public static Task<T> Read<T>(Func<T> read, CancellationToken cancellationToken) =>
        Read(() => Task.FromResult(read()), cancellationToken);
}
