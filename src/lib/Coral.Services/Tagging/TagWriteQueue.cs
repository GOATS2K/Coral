using System.Threading.Channels;

namespace Coral.Services.Tagging;

/// <summary>
/// The one queue for everything the tag editor changes: tag writes, renames, covers, waiting writes, undo and the
/// recovery. In the server its work runs in the scan worker's queue (<see cref="Owner"/>), so no scan and no file event
/// ever runs beside a move, and two changes never touch one file at once. Without an owner (tests, the CLI) its own
/// reader runs them in turn.
/// </summary>
public class TagWriteQueue
{
    /// <summary>Queues work with the one owner of the library's files (the scan worker); null: this queue's own reader.</summary>
    public Func<Func<CancellationToken, Task>, ValueTask>? Owner { get; set; }

    private readonly Channel<Func<CancellationToken, Task>> _work =
        Channel.CreateUnbounded<Func<CancellationToken, Task>>(new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<Func<CancellationToken, Task>> Reader => _work.Reader;

    /// <summary>Runs the work in turn and returns its result.</summary>
    public async Task<T> Run<T>(Func<CancellationToken, Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<CancellationToken, Task> job = async cancellationToken =>
        {
            try
            {
                done.SetResult(await work(cancellationToken));
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        };
        if (Owner != null)
            await Owner(job);
        else
            await _work.Writer.WriteAsync(job);
        return await done.Task;
    }

    /// <summary>Queues work nobody waits for (waiting writes when a file is free).</summary>
    public void Post(Func<CancellationToken, Task> work)
    {
        if (Owner != null)
            _ = Owner(work).AsTask();
        else
            _work.Writer.TryWrite(work);
    }
}
