using System.Threading.Channels;

namespace Coral.Inference;

/// <summary>
/// Runs every GPU model call on one dedicated thread, in the order they come. ONNX Runtime's CUDA provider keeps
/// state (library handles, workspaces) for each thread that calls a session: with the calls spread over the workers'
/// threads, GPU memory grew from 1.8 GB with one worker to about 7 GB with 12. The GPU was busy about a fifth of the
/// time, so one thread is enough to feed it.
/// </summary>
internal sealed class GpuRunner : IDisposable
{
    private sealed record Call(Action Run, TaskCompletionSource Done);

    private readonly Channel<Call> _calls = Channel.CreateUnbounded<Call>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Thread _thread;

    public GpuRunner()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Coral GPU inference" };
        _thread.Start();
    }

    /// <summary>Runs <paramref name="run"/> on the GPU thread and waits for it; its exception is rethrown here.</summary>
    /// <exception cref="ObjectDisposedException">The runner was disposed.</exception>
    public void Invoke(Action run)
    {
        var call = new Call(run, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        if (!_calls.Writer.TryWrite(call)) throw new ObjectDisposedException(nameof(GpuRunner));
        call.Done.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _calls.Writer.TryComplete();
        if (Thread.CurrentThread != _thread) _thread.Join();
    }

    private void Loop()
    {
        // A dedicated thread, so it may block while it waits for the next call.
        while (_calls.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
        {
            while (_calls.Reader.TryRead(out var call))
            {
                try
                {
                    call.Run();
                    call.Done.SetResult();
                }
                catch (Exception ex)
                {
                    call.Done.SetException(ex);
                }
            }
        }
    }
}
