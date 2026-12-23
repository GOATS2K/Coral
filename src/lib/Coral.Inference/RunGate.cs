namespace Coral.Inference;

/// <summary>
/// Counts the calls that are inside a model, so it is freed only when the last one has left. ONNX Runtime doesn't check:
/// a session freed during a call takes the process down.
/// </summary>
internal sealed class RunGate
{
    /// <summary>In <see cref="_state"/>, beside the number of calls: no new call may start.</summary>
    private const int Closed = 1 << 30;

    private int _state;
    private readonly TaskCompletionSource _empty = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Runs <paramref name="call"/>, which <see cref="Close"/> then waits for.</summary>
    /// <exception cref="ObjectDisposedException">The gate is closed.</exception>
    public void Run(Action call)
    {
        Enter();
        try
        {
            call();
        }
        finally
        {
            if (Interlocked.Decrement(ref _state) == Closed) _empty.TrySetResult();
        }
    }

    private void Enter()
    {
        while (true)
        {
            var state = Volatile.Read(ref _state);
            ObjectDisposedException.ThrowIf((state & Closed) != 0, this);
            if (Interlocked.CompareExchange(ref _state, state + 1, state) == state) return;
        }
    }

    /// <summary>Lets no new call in and waits for the ones inside. Can be called again.</summary>
    public void Close()
    {
        if ((Interlocked.Or(ref _state, Closed) & ~Closed) == 0) _empty.TrySetResult();
        _empty.Task.GetAwaiter().GetResult();
    }
}
